// 다른 PC 봇 얼굴이 끊기는 경우(0.3.8).
//  1) Orca 1.4.287: 설치본 CLI 클라이언트 모듈이 환경 저장소를 워커 스레드로 띄우려다 'Cannot find module
//     …-worker-entry.js' 로 실패했다. 가짜 설치본(같은 폴더 구조, 같은 실패 조건)으로 얼굴 읽기 스크립트를 실제로 돌린다.
//  2) 워커가 다시 뜬 뒤 다른 PC 가 꺼져 있거나 얼굴 읽기가 실패해도, 지난번에 받은 얼굴이 남아야 한다.
import { assert, mockHost, mountWorker, test } from 'orca/testing'
import type { OrcaWorkerApi } from 'orca/worker'
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import * as main from './worker'
import { lastCliError, readLooks, toBotInfos, type BotReader, type ListedBot, type RemoteLook } from './bots'

process.env.ORCA_INBOX_BRIDGE = 'off'

const SERVER = 'other-pc'
const REMOTE_ID = '00000000-0000-4000-8000-000000000001'

/**
 * 가짜 Orca 설치본 out/ 을 만든다. inlineNeeded 면 1.4.287 처럼 인라인 전환 없이 부르면 실패한다.
 * withStore 가 false 면 예전 Orca 처럼 실행 모듈이 없다.
 */
function fakeOrca(inlineNeeded: boolean, withStore: boolean): string {
  const out = join(mkdtempSync(join(tmpdir(), 'inbox-fake-orca-')), 'out')
  const runtime = join(out, 'cli', 'runtime')
  const store = join(out, 'shared', 'remote-runtime', 'host-store')
  mkdirSync(runtime, { recursive: true })
  mkdirSync(store, { recursive: true })
  if (withStore) {
    writeFileSync(
      join(store, 'runtime-environment-store-execution.js'),
      [
        'let inline = false',
        'exports.useInlineEnvironmentStoreForCli = () => { inline = true }',
        'exports.environmentStoreRunsInline = () => inline',
        'exports.closeAdmittedEnvironmentStore = () => Promise.resolve()',
        ''
      ].join('\n')
    )
  }
  const client = [
    "const path = require('path')",
    "const fs = require('fs')",
    "const storeFile = path.join(__dirname, '..', '..', 'shared', 'remote-runtime', 'host-store', 'runtime-environment-store-execution.js')",
    'class RuntimeClient {',
    '  constructor(a, b, c, server) { this.server = server }',
    '  async call(method, params) {',
    `    const inline = fs.existsSync(storeFile) && require(storeFile).environmentStoreRunsInline()`,
    `    if (${inlineNeeded} && !inline) throw new Error("Cannot find module '" + path.join(path.dirname(storeFile), 'runtime-environment-store-worker-entry.js') + "'")`,
    `    if (this.server !== ${JSON.stringify(SERVER)}) throw new Error('unknown server')`,
    "    if (method === 'bots.list') return { result: { bots: [",
    `      { id: ${JSON.stringify(REMOTE_ID)}, name: 'Remote Bot', avatar: 'mascot:T1', avatarColor: '#c5dfb5', avatarRevision: 17 },`,
    "      { id: 'photo-bot', name: 'Photo Bot', avatar: 'upload:3' }",
    '    ] } }',
    "    if (method === 'bots.avatar.read') return { result: { png: 'iVBORw0KGgo=' } }",
    "    throw new Error('unknown method ' + method)",
    '  }',
    '}',
    'exports.RuntimeClient = RuntimeClient',
    ''
  ].join('\n')
  writeFileSync(join(runtime, 'client.js'), client)
  return join(runtime, 'client.js')
}

async function withCli<T>(fn: () => Promise<T>): Promise<T> {
  const before = process.env.ORCA_INBOX_CLI
  process.env.ORCA_INBOX_CLI = 'on'
  try {
    return await fn()
  } finally {
    if (before === undefined) delete process.env.ORCA_INBOX_CLI
    else process.env.ORCA_INBOX_CLI = before
  }
}

test('Orca 1.4.287 설치본 구조: 환경 저장소를 인라인으로 돌려 다른 PC 봇 얼굴을 읽는다', async () => {
  const looks = await withCli(() => readLooks(SERVER, fakeOrca(true, true)))
  assert.ok(looks, `얼굴을 못 읽음: ${lastCliError}`)
  const remote = looks.find((l) => l.id === REMOTE_ID)
  assert.equal(remote?.avatar, 'mascot:T1')
  assert.equal(remote?.avatarColor, '#c5dfb5')
  assert.equal(remote?.avatarRevision, 17)
  assert.equal(looks.find((l) => l.id === 'photo-bot')?.png, 'iVBORw0KGgo=')
})

test('예전 Orca 설치본(실행 모듈 없음)에서도 그대로 읽는다', async () => {
  const looks = await withCli(() => readLooks(SERVER, fakeOrca(false, false)))
  assert.ok(looks, `얼굴을 못 읽음: ${lastCliError}`)
  assert.equal(looks.length, 2)
})

test('가짜 설치본이 실제 실패를 재현하는지: 인라인 전환을 못 하면 0.3.7 과 같은 오류로 null', async () => {
  // 실행 모듈이 없는데 인라인이 필요한 설치본 = 0.3.7 이 1.4.287 에서 겪은 것과 같은 실패
  const looks = await withCli(() => readLooks(SERVER, fakeOrca(true, false)))
  assert.equal(looks, null)
  assert.match(lastCliError, /worker-entry\.js/)
})

const REMOTE: ListedBot = { id: REMOTE_ID, name: 'Remote Bot', agent: 'claude', server: { name: SERVER, on: SERVER } }

type Up = { bots: boolean; remoteListed: boolean; looks: boolean }

/** 저장소를 테스트가 들고 있다가 워커를 다시 띄울 때 넘긴다. */
async function start(store: Map<string, unknown>, up: Up, calls: string[]) {
  const reader: BotReader = {
    bots: async () => (up.bots ? toBotInfos(up.remoteListed ? [REMOTE] : [], [], new Map([[SERVER, 'env-1']])) : null),
    localBots: () => [],
    needsYou: async () => (up.bots && up.remoteListed ? [] : null),
    chats: async () => (up.bots && up.remoteListed ? [] : null),
    chatPanes: async () => ({ panes: new Map(), homes: [] }),
    looks: async (server): Promise<RemoteLook[] | null> => {
      calls.push(server)
      return up.looks ? [{ id: REMOTE_ID, name: 'Remote Bot', avatar: 'mascot:T1', avatarColor: '#c5dfb5', avatarRevision: 17, png: null }] : null
    }
  }
  const host = mockHost({ results: { 'workspace.list': { workspaces: [], truncated: false } } })
  const logs: string[] = []
  let inbox: main.Inbox | undefined
  const module = {
    default: async (orca: OrcaWorkerApi) => {
      const storage = {
        get: async (k: string) => store.get(k) ?? null,
        set: async (k: string, v: unknown) => void store.set(k, JSON.parse(JSON.stringify(v))),
        delete: async (k: string) => void store.delete(k)
      }
      const log = (m: string) => void logs.push(m)
      // orca 는 고정된 객체라 Proxy 로 바꿀 수 없다. orca 를 원형으로 둔 새 객체에서 storage·log 만 덮는다.
      const wrapped = Object.create(orca, { storage: { value: storage }, log: { value: log } }) as OrcaWorkerApi
      inbox = await main.activateWith(wrapped, reader, {
        remoteWaitMs: 100,
        lookTimes: { ttl: 60_000, retry: 60_000, miss: 60_000 }
      })
    },
    deactivate: main.deactivate
  }
  const worker = await mountWorker(module as never, { host })
  return { worker, inbox: inbox!, logs }
}

const wait = (ms: number) => new Promise((r) => setTimeout(r, ms))
const key = `${REMOTE_ID}@${SERVER}`
const FACE = 'mascot:T1|#c5dfb5||17|'

test('워커가 다시 뜬 뒤 다른 PC 가 꺼져 있고 얼굴 읽기도 실패해도, 지난번 얼굴이 남는다', async () => {
  const store = new Map<string, unknown>()
  const calls: string[] = []
  const first = await start(store, { bots: true, remoteListed: true, looks: true }, calls)
  await first.inbox.sync()
  await wait(30)
  assert.equal(first.inbox.faces()[key], FACE)
  await first.worker.deactivate()
  assert.ok(store.has('remote.v1'), '다른 PC 봇 정보가 저장되지 않음')

  // Orca 업데이트 등으로 워커가 다시 뜸. 다른 PC 꺼짐(bot list 실패) + 얼굴 읽기 실패
  const again = await start(store, { bots: false, remoteListed: false, looks: false }, calls)
  // 동기화 전(뜨자마자)에도 얼굴이 있다
  assert.equal(again.inbox.faces()[key], FACE)
  await again.inbox.sync()
  await wait(30)
  assert.equal(again.inbox.faces()[key], FACE)
  assert.ok(again.inbox.avatarPngFor(key), '저장된 얼굴로 PNG 를 못 그림')
  // 저장된 얼굴은 곧바로 다시 확인한다(그 사이 바뀌었을 수 있다)
  assert.ok(calls.length >= 2)
  await again.worker.deactivate()
})

test('bot list 는 되지만 다른 PC 봇이 하나도 안 나오면(그 PC 꺼짐) 지난번 봇과 얼굴을 둔다', async () => {
  const store = new Map<string, unknown>()
  const up: Up = { bots: true, remoteListed: true, looks: true }
  const s = await start(store, up, [])
  await s.inbox.sync()
  await wait(30)
  up.remoteListed = false
  await s.inbox.sync()
  await wait(30)
  assert.equal(s.inbox.faces()[key], FACE)
  assert.ok(s.inbox.avatarPngFor(key))
  await s.worker.deactivate()
})

test('같은 CLI 실패는 동기화마다 다시 남기지 않는다', async () => {
  const s = await start(new Map(), { bots: true, remoteListed: true, looks: true }, [])
  for (let i = 0; i < 3; i++) {
    // 실제 읽기로 같은 실패(모르는 서버)를 일으킨 뒤 동기화
    await withCli(() => readLooks('no-such-server', fakeOrca(false, false)))
    await s.inbox.sync()
  }
  assert.equal(s.logs.filter((m) => m.includes('CLI 읽기 실패')).length, 1)
  await s.worker.deactivate()
})
