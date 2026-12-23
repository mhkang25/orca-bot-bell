// 워커: 봇의 질문과 메시지를 모으고, 답한 질문은 지우고, 읽음·지우기·이동을 처리하는지. 위젯 연결(HTTP)도 본다.
import { assert, mockHost, mountWorker, test } from 'orca/testing'
import type { OrcaWorkerApi } from 'orca/worker'
import * as main from './worker'
import type { BotChat, BotInfo, BotReader, ChatPane, NeedsYouItem } from './bots'
import { startBridge } from './bridge'
import { sanitize, unreadCount, type Notice } from './model'
import { mkdtempSync, readFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

process.env.ORCA_INBOX_BRIDGE = 'off'
process.env.ORCA_INBOX_CLI = 'off'

const seal: BotInfo = { id: 'b2', name: 'Helper Bot', agent: 'claude', avatar: 'mascot:H2', avatarColor: null, dir: 'C:\\bots\\bot-2', server: null, hostId: 'local' }

type World = { items: NeedsYouItem[]; chats: BotChat[]; panes: Map<string, ChatPane>; closed?: BotChat[] | null; allReads?: number }

const question = (eventId: string): NeedsYouItem => ({
  uid: 'item-1',
  number: 12,
  title: '커밋 방법',
  status: 'needs_you',
  chat: { id: 'home-1', kind: 'home', title: 'Home' },
  question: { eventId, text: '커밋은 어떻게 할까요?', gist: '커밋은 어떻게 할까요?' },
  lastActivityAt: 100
})

const homeChat = (said: string, at: number): BotChat => ({
  id: 'home-1',
  title: 'Home',
  lastActivityAt: at,
  lastSaid: said,
  home: true,
  closed: false
})

const done = (unread = true): ChatPane => ({ state: 'done', unread, listed: true })

const ws = {
  workspaces: [{ id: 'folder:seal', kind: 'folder', name: 'Helper Bot', path: 'C:/bots/bot-2', branch: null, hostId: 'local' }],
  truncated: false
}

async function start(world: World, storage?: Record<string, any>) {
  const reader: BotReader = {
    bots: async () => [seal],
    localBots: () => [seal],
    needsYou: async () => world.items,
    chats: async (_bot, all) => {
      if (!all) return world.chats
      world.allReads = (world.allReads ?? 0) + 1
      return world.closed === null ? null : [...world.chats, ...(world.closed ?? [])]
    },
    chatPanes: async () => ({ panes: world.panes, homes: [] }),
    looks: async () => null
  }
  const host = mockHost({ storage, results: { 'workspace.list': ws, 'workspace.open': { opened: true } } })
  let inbox: main.Inbox | undefined
  const module = {
    default: async (orca: OrcaWorkerApi) => {
      inbox = await main.activateWith(orca, reader)
    },
    deactivate: main.deactivate
  }
  const worker = await mountWorker(module as never, { host })
  if (!inbox) throw new Error('activate did not run')
  return { host, worker, inbox }
}

type S = {
  items: { id: string; kind: string; unread: boolean; bot: string; avatar: string; workspaceId: string | null }[]
}

test('질문을 모으고, 답하면(Needs you 에서 빠지면) 지운다', async () => {
  const world: World = { items: [question('e1')], chats: [], panes: new Map() }
  const { worker, inbox } = await start(world)
  let s = (await inbox.sync()) as S
  assert.equal(s.items.length, 1)
  assert.equal(s.items[0].kind, 'question')
  assert.equal(s.items[0].bot, 'Helper Bot')
  assert.equal(s.items[0].avatar, 'assets/mascots/H2.png')
  assert.equal(s.items[0].workspaceId, 'folder:seal')
  world.items = []
  s = (await inbox.sync()) as S
  assert.equal(s.items.length, 0)
  assert.deepEqual(worker.refusals, [])
  await worker.deactivate()
})

test('사용자가 안 본 봇 메시지만 알림으로, NO_REPLY·일하는 중·이미 본 채팅은 뺀다', async () => {
  const world: World = {
    items: [],
    chats: [homeChat('**토큰 사용량** 5시간 32%', 200)],
    panes: new Map([['home-1', done()]])
  }
  const { host, worker, inbox } = await start(world)
  let s = (await inbox.sync()) as S
  assert.deepEqual(
    s.items.map((n) => n.kind),
    ['message']
  )
  // 누르면 봇 작업공간을 열고 목록에서 사라진다
  assert.deepEqual(await inbox.open(s.items[0].id), { opened: true, chat: false })
  assert.deepEqual(host.callsOf('workspace.open').at(-1), { workspaceId: 'folder:seal' })
  s = inbox.state() as S
  assert.equal(s.items.length, 0)
  // 같은 메시지는 다시 생기지 않는다
  s = (await inbox.sync()) as S
  assert.equal(s.items.length, 0)
  world.chats = [homeChat('NO_REPLY', 300)]
  assert.equal(((await inbox.sync()) as S).items.length, 0)
  world.chats = [homeChat('새 브리핑', 400)]
  world.panes.set('home-1', { state: 'working', unread: true, listed: true })
  assert.equal(((await inbox.sync()) as S).items.length, 0)
  world.panes.set('home-1', done(false))
  assert.equal(((await inbox.sync()) as S).items.length, 0)
  world.panes.set('home-1', done())
  assert.equal(((await inbox.sync()) as S).items.length, 1)
  assert.deepEqual(worker.refusals, [])
  await worker.deactivate()
})

test('질문 무렵 같은 채팅에 남긴 말은 메시지로 또 만들지 않고, 질문은 눌러도 남는다', async () => {
  const world: World = {
    items: [question('e1')],
    chats: [homeChat('워커가 확인할 것 3가지를 물어 왔어요.', 200)],
    panes: new Map([['home-1', done()]])
  }
  const { worker, inbox } = await start(world)
  const s = (await inbox.sync()) as S
  assert.deepEqual(
    s.items.map((n) => n.kind),
    ['question']
  )
  await inbox.open(s.items[0].id)
  const after = inbox.state() as S
  assert.equal(after.items.length, 1)
  // 눌러도 답이 달리기 전까지는 안 읽음(개수에 든다)
  assert.equal(after.items[0].unread, true)
  await worker.deactivate()
})

test('메시지는 휴지통(지우기)으로 없어지고, 미해결 질문은 지우기에도 남아 개수에 든다', async () => {
  const world: World = {
    items: [question('e1')],
    chats: [homeChat('아침 브리핑', 3_600_000)],
    panes: new Map([['home-1', done()]])
  }
  const { worker, inbox } = await start(world)
  let s = (await inbox.sync()) as S
  const [msg, q] = s.items
  assert.equal(msg.kind, 'message')
  assert.equal(q.kind, 'question')
  s = (await inbox.remove(msg.id)) as S
  assert.deepEqual(
    s.items.map((n) => n.id),
    [q.id]
  )
  // 지운 메시지는 다음 동기화 때 다시 생기지 않는다
  s = (await inbox.sync()) as S
  assert.deepEqual(
    s.items.map((n) => n.id),
    [q.id]
  )
  s = (await inbox.remove(q.id)) as S
  assert.equal(s.items.length, 1)
  assert.equal(unreadCount(inbox.items), 1)
  // 답이 달리면(Needs you 에서 빠지면) 그때 사라진다
  world.items = []
  s = (await inbox.sync()) as S
  assert.equal(s.items.length, 0)
  await worker.deactivate()
})

test('알림 모두 지우기: 메시지는 전부 사라지고 다시 살아나지 않으며, 질문은 답할 때까지 남는다', async () => {
  const world: World = {
    items: [question('e1')],
    chats: [homeChat('아침 브리핑', 3_600_000)],
    panes: new Map([['home-1', done()]])
  }
  const { worker, inbox } = await start(world)
  let s = (await inbox.sync()) as S
  assert.deepEqual(s.items.map((n) => n.kind).sort(), ['message', 'question'])
  s = (await inbox.clearMessages()) as S
  assert.deepEqual(
    s.items.map((n) => n.kind),
    ['question']
  )
  assert.equal(unreadCount(inbox.items), 1)
  // 그 채팅이 아직 안 읽음이어도 같은 메시지는 다시 생기지 않는다
  s = (await inbox.sync()) as S
  assert.deepEqual(
    s.items.map((n) => n.kind),
    ['question']
  )
  // 봇이 새로 말하면 새 알림은 다시 생긴다
  world.chats = [homeChat('저녁 보고', 7_200_000)]
  s = (await inbox.sync()) as S
  assert.deepEqual(s.items.map((n) => n.kind).sort(), ['message', 'question'])
  await worker.deactivate()
})

test('지운 기록에 없는 예전 저장 메시지도 알림 모두 지우기 뒤에는 다시 살아나지 않는다', async () => {
  const world: World = { items: [], chats: [homeChat('아침 브리핑', 3_600_000)], panes: new Map([['home-1', done()]]) }
  const id = 'm:home-1:3600000'
  const stored = [{ id, kind: 'message', title: 'Home', body: '아침 브리핑', bot: 'Helper Bot', botId: 'b2', avatar: '', chatId: 'home-1', workspaceId: null, itemNumber: null, at: 3_600_000, unread: true }]
  // 저장소에는 메시지가 있지만 지운 기록(seenMessages.v2)은 비어 있다
  const { worker, inbox } = await start(world, { 'items.v2': stored })
  assert.ok(inbox.items.some((n) => n.id === id))
  await inbox.clearMessages()
  const after = (await inbox.sync()) as S
  assert.equal(after.items.length, 0)
  await worker.deactivate()
})

test('예전에 읽음으로 저장된 미해결 질문은 다시 개수에 든다', async () => {
  const stored = [
    {
      id: 'q:item-1:e1',
      kind: 'question',
      title: '커밋 방법',
      body: '',
      bot: 'Helper Bot',
      botId: 'b2',
      avatar: '',
      chatId: null,
      workspaceId: null,
      itemNumber: 12,
      at: 1,
      unread: false
    }
  ]
  const host = mockHost({ storage: { 'items.v2': stored } })
  const worker = await mountWorker(main, { host })
  const s = await worker.host.data()
  void s
  await worker.deactivate()
  const items = sanitize(stored)
  assert.equal(items[0].unread, true)
  assert.equal(unreadCount(items), 1)
})

test('실제 activate 는 CLI 없이도 뜨고, 상태 표시줄 항목은 숨긴다', async () => {
  const host = mockHost()
  const worker = await mountWorker(main, { host })
  assert.deepEqual(host.callsOf('statusBar.update').at(-1), { id: 'inbox-unread', visible: false })
  assert.deepEqual(worker.refusals, [])
  await worker.deactivate()
})

test('위젯이 없으면 상태 표시줄에 기다리는 수를 보이고, 위젯이 한 번 붙으면 숨긴다', async () => {
  const host = mockHost()
  const worker = await mountWorker({ default: (orca: OrcaWorkerApi) => {
    const box = { items: [] as Notice[] }
    const status = new main.StatusFallback(orca, box)
    status.update()
    box.items = [
      { id: 'q', kind: 'question', unread: true } as unknown as Notice,
      { id: 'm', kind: 'message', unread: true } as unknown as Notice
    ]
    status.update()
    status.widgetSeen()
  } }, { host })
  const calls = host.callsOf('statusBar.update') as Array<{ visible: boolean; text?: string; tone?: string }>
  assert.equal(calls[0].visible, false)
  assert.equal(calls[1].visible, true)
  assert.equal(calls[1].text, 'Bot Bell 2')
  assert.equal(calls[1].tone, 'warning')
  assert.equal(calls.at(-1)?.visible, false)
  await worker.deactivate()
})

test('위젯 연결: 토큰이 맞아야 목록을 주고, 휴지통(지우기)을 받는다', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'inbox-bridge-'))
  process.env.ORCA_INBOX_DIR = dir
  delete process.env.ORCA_INBOX_BRIDGE
  const items = [{ id: 'x', unread: true }] as unknown as Notice[]
  const removed: string[] = []
  const target = {
    get items() {
      return items
    },
    rev: 1,
    open: async () => ({ opened: true }),
    remove: async (id: string) => void removed.push(id),
    clearMessages: async () => void removed.push('*'),
    sync: async () => undefined,
    avatarPngFor: () => null
  }
  const bridge = await startBridge(target, () => undefined, { ports: [0] })
  try {
    assert.ok(bridge)
    const endpoint = JSON.parse(readFileSync(join(dir, 'endpoint.json'), 'utf8')) as { port: number; token: string }
    const base = `http://127.0.0.1:${endpoint.port}`
    assert.equal((await fetch(`${base}/api/state`)).status, 401)
    const state = (await (await fetch(`${base}/api/state`, { headers: { 'x-orca-inbox-token': endpoint.token } })).json()) as { unread: number }
    assert.equal(state.unread, 1)
    await fetch(`${base}/api/remove`, {
      method: 'POST',
      headers: { 'x-orca-inbox-token': endpoint.token, 'content-type': 'application/json' },
      body: JSON.stringify({ id: 'x' })
    })
    assert.deepEqual(removed, ['x'])
    // 알림 모두 지우기: 새 경로와 0.3.1 위젯이 부르는 예전 경로 모두
    for (const path of ['/api/clear', '/api/markAll']) {
      const r = await fetch(`${base}${path}`, { method: 'POST', headers: { 'x-orca-inbox-token': endpoint.token }, body: '{}' })
      assert.equal(r.status, 200)
    }
    assert.deepEqual(removed, ['x', '*', '*'])
    // 없앤 읽음 전환 경로는 더 받지 않는다
    const gone = await fetch(`${base}/api/read`, { method: 'POST', headers: { 'x-orca-inbox-token': endpoint.token }, body: '{}' })
    assert.equal(gone.status, 404)
  } finally {
    await bridge?.close()
    process.env.ORCA_INBOX_BRIDGE = 'off'
  }
})

test('알림을 누르면 이 PC 봇은 그 채팅을 열고, 못 열면 chatOnly 는 작업공간을 열지 않고 메시지를 남긴다(0.5.3)', async () => {
  const world: World = { items: [], chats: [homeChat('브리핑 끝', 200)], panes: new Map([['home-1', done()]]) }
  const { host, worker, inbox } = await start(world)
  await inbox.sync()
  world.items = [{ ...question('e1'), lastActivityAt: 900 }]
  await inbox.sync()
  const calls: string[] = []
  const ok = async (chatId: string, bot: string) => (calls.push(`${chatId} ${bot}`), true)
  const fail = async (chatId: string, bot: string) => (calls.push(`${chatId} ${bot}`), false)
  const opens = () => host.callsOf('workspace.open').length
  const before = opens()
  const msg = inbox.items.find((n) => n.kind === 'message')!
  // 못 열면 chatOnly: 작업공간도 안 열고 메시지도 남긴다(위젯이 Home 딥링크를 연다)
  assert.deepEqual(await inbox.open(msg.id, { chatOnly: true, openChat: fail }), { opened: false, chat: false })
  assert.equal(opens(), before)
  assert.ok(inbox.items.some((n) => n.id === msg.id))
  // 열면 메시지는 읽은 것으로 지운다
  assert.deepEqual(await inbox.open(msg.id, { chatOnly: true, openChat: ok }), { opened: true, chat: true })
  assert.equal(inbox.items.some((n) => n.id === msg.id), false)
  assert.equal(opens(), before)
  // 질문은 그 질문을 남긴 채팅을 열고 남는다
  const q = inbox.items.find((n) => n.kind === 'question')!
  assert.deepEqual(await inbox.open(q.id, { chatOnly: true, openChat: ok }), { opened: true, chat: true })
  assert.ok(inbox.items.some((n) => n.id === q.id))
  assert.deepEqual(calls, ['home-1 Helper Bot', 'home-1 Helper Bot', 'home-1 Helper Bot'])
  // 예전 위젯(chatOnly 없음)은 못 열면 예전처럼 작업공간을 연다
  assert.deepEqual(await inbox.open(q.id, { openChat: fail }), { opened: true, chat: false })
  assert.equal(opens(), before + 1)
  await worker.deactivate()
})

test('없어진 채팅은 미리 확인해 누를 때 CLI 를 부르지 않고, 닫혔거나 모르는 채팅은 부른다(0.5.3)', async () => {
  const old = { ...question('e1'), chat: { id: 'old-1', kind: 'home', title: 'Home' } }
  const calls: string[] = []
  const openChat = async (chatId: string) => (calls.push(chatId), false)
  const click = async (world: World) => {
    const { worker, inbox } = await start(world)
    await inbox.sync()
    await inbox.chatCheck
    calls.length = 0
    const q = inbox.items.find((n) => n.kind === 'question')!
    const r = await inbox.open(q.id, { chatOnly: true, openChat })
    assert.deepEqual(r, { opened: false, chat: false })
    // 다시 동기화해도 확인한 결과를 쓰고 또 읽지 않는다
    const reads = world.allReads ?? 0
    await inbox.sync()
    await inbox.chatCheck
    if (world.closed !== null) assert.equal(world.allReads ?? 0, reads)
    await worker.deactivate()
    return [...calls]
  }
  const base = () => ({ items: [old], chats: [homeChat('안녕', 200)], panes: new Map<string, ChatPane>() })
  // 열린 목록에도 닫힌 목록에도 없음: 바로 Home 으로
  assert.deepEqual(await click(base()), [])
  // 닫힌 채팅은 다시 열릴 수 있으니 연다
  assert.deepEqual(await click({ ...base(), closed: [{ ...homeChat('끝', 100), id: 'old-1', closed: true }] }), ['old-1'])
  // 닫힌 목록을 못 읽었거나, 채팅이 하나도 안 나오거나, worktree ps 에 보이면 정하지 않고 CLI 에 맡긴다
  assert.deepEqual(await click({ ...base(), closed: null }), ['old-1'])
  assert.deepEqual(await click({ ...base(), chats: [] }), ['old-1'])
  assert.deepEqual(await click({ ...base(), panes: new Map([['old-1', done()]]) }), ['old-1'])
})
