// 페어링된 다른 PC 의 봇. 아래 고정값은 한 PC 에서 실제로 받은 출력의 모양을 그대로 줄인 것이다
// (orca bot list / environment list / worktree ps --json, orca bot chats·item list --environment other-pc --json).
// 본문 글은 바꿔 넣었다. 실제 CLI 로 한 번 돌려 보는 것은 live.test.ts.
import { assert, mockHost, mountWorker, test } from 'orca/testing'
import type { OrcaWorkerApi } from 'orca/worker'
import * as main from './worker'
import { botKey, parsePs, toBotInfos, type BotChat, type BotInfo, type BotReader, type ListedBot, type NeedsYouItem, type PsResult, type RemoteLook } from './bots'

process.env.ORCA_INBOX_BRIDGE = 'off'
process.env.ORCA_INBOX_CLI = 'off'

const ENV_ID = '754981a4-3e1c-4bd6-abd8-8878ce3ffc37'
const HOST = `runtime:${ENV_ID}`

// orca bot list --json 의 result.bots (Remote Bot는 다른 PC)
const listed: ListedBot[] = [
  { id: 'ce817151-49ea-4b0b-aa12-734d608f1f9b', name: 'Mail Bot', agent: 'claude' },
  { id: 'ae2df936-4f47-4248-a27a-abddf09f1fcd', name: 'Remote Bot', agent: 'claude', server: { name: 'other-pc', on: 'other-pc' } }
]

// 이 PC 의 bot.json (Mail Bot). 다른 PC 의 Remote Bot도 같은 폴더 이름(bot-2)을 쓴다.
const mailSeal: BotInfo = {
  id: 'ce817151-49ea-4b0b-aa12-734d608f1f9b',
  name: 'Mail Bot',
  agent: 'claude',
  avatar: 'mascot:H2',
  avatarColor: null,
  dir: 'C:\\Users\\me\\.orca\\bots\\bot-2',
  server: null,
  hostId: 'local'
}

// orca worktree ps --since 7d --json (이 PC 에서 부른 것 하나에 다른 PC 작업공간도 나온다)
const ps: PsResult = {
  worktrees: [
    {
      hostId: HOST,
      path: 'C:\\Users\\me\\.orca\\bots\\bot-2',
      bot: 'Remote Bot',
      botHome: true,
      agents: [
        {
          paneKey: 'structured-agent-session-225c4265-cfad-4259-ac7e-2c3a5e997c57:25f0dc6a-7610-4cbd-a9c4-43f86646c6d7',
          state: 'done',
          activity: { listed: true, unread: true }
        }
      ]
    },
    {
      hostId: 'local',
      path: 'C:\\Users\\me\\.orca\\bots\\bot-2',
      bot: 'Mail Bot',
      botHome: true,
      agents: [
        {
          paneKey: 'structured-agent-session-0839cf2a-5a58-4fac-a8ad-19a02aba5a37:e2e8580c-c2ab-4877-a3b1-ac3589ae7cf9',
          state: 'done',
          activity: { listed: true, unread: true }
        }
      ]
    }
  ]
}

const remoteChat: BotChat = {
  id: '225c4265-cfad-4259-ac7e-2c3a5e997c57',
  title: 'Home',
  lastActivityAt: 1795784839620,
  lastSaid: '설치 파일이 오면 바로 설치하고 확인할게요.',
  home: true,
  closed: false
}

const localChat: BotChat = {
  id: '0839cf2a-5a58-4fac-a8ad-19a02aba5a37',
  title: 'Home',
  lastActivityAt: 1795784474076,
  lastSaid: '아침 메일 브리핑입니다.',
  home: true,
  closed: false
}

const remoteQuestion: NeedsYouItem = {
  uid: 'item-r1',
  number: 2,
  title: '설치 파일',
  status: 'needs_you',
  chat: { id: remoteChat.id, kind: 'home', title: 'Home' },
  question: { eventId: 'ev-r1', text: '어느 폴더에 둘까요?', gist: '어느 폴더에 둘까요?' },
  lastActivityAt: 1795784000000
}

// workspace.list: 두 PC 의 봇 홈이 같은 경로다
const ws = {
  workspaces: [
    { id: 'folder:6fde3371', kind: 'folder', name: 'Mail Bot', path: 'C:\\Users\\me\\.orca\\bots\\bot-2', branch: null, hostId: 'local' },
    { id: 'folder:1ecdcaec', kind: 'folder', name: 'Remote Bot', path: 'C:\\Users\\me\\.orca\\bots\\bot-2', branch: null, hostId: HOST }
  ],
  truncated: false
}

type Remote = {
  up: boolean
  delayMs: number
  items: NeedsYouItem[]
  chats: BotChat[]
  calls: string[]
  /** orca bot list 에 더 나오는 다른 PC 봇(새로 만든 봇 등). */
  more?: ListedBot[]
  /** bots.list 로 받는 얼굴. 없으면 Remote Bot T1 하나. */
  looks?: RemoteLook[]
}

const MALLANG_ID = 'ae2df936-4f47-4248-a27a-abddf09f1fcd'

const wait = (ms: number) => new Promise((r) => setTimeout(r, ms))

async function start(remote: Remote, lookTimes?: { ttl: number; retry: number; miss: number }) {
  const envIds = new Map([['other-pc', ENV_ID]])
  const reader: BotReader = {
    bots: async () => {
      await wait(remote.delayMs)
      return remote.up ? toBotInfos([...listed, ...(remote.more ?? [])], [mailSeal], envIds) : null
    },
    localBots: () => [mailSeal],
    needsYou: async (bot) => {
      if (!bot.server) return []
      remote.calls.push(`items ${bot.name} --environment ${bot.server}`)
      await wait(remote.delayMs)
      return remote.up ? remote.items : null
    },
    chats: async (bot) => {
      if (!bot.server) return [localChat]
      remote.calls.push(`chats ${bot.name} --environment ${bot.server}`)
      await wait(remote.delayMs)
      return remote.up ? remote.chats : null
    },
    chatPanes: async () => parsePs(ps),
    looks: async (server) => {
      remote.calls.push(`looks --environment ${server}`)
      return remote.up ? remote.looks ?? [{ id: MALLANG_ID, avatar: 'mascot:T1', avatarColor: '#c5dfb5', png: null }] : null
    }
  }
  const host = mockHost({ results: { 'workspace.list': ws, 'workspace.open': { opened: true } } })
  let inbox: main.Inbox | undefined
  const module = {
    default: async (orca: OrcaWorkerApi) => {
      inbox = await main.activateWith(orca, reader, { remoteWaitMs: 100, lookTimes })
    },
    deactivate: main.deactivate
  }
  const worker = await mountWorker(module as never, { host })
  if (!inbox) throw new Error('activate did not run')
  return { host, worker, inbox }
}

test('bot list 의 다른 PC 봇은 server 와 runtime hostId 를 갖고, 열쇠에 서버가 붙는다', () => {
  const bots = toBotInfos(listed, [mailSeal], new Map([['other-pc', ENV_ID]]))
  const mallang = bots.find((b) => b.name === 'Remote Bot')
  assert.equal(mallang?.server, 'other-pc')
  assert.equal(mallang?.hostId, HOST)
  assert.equal(botKey(mallang!), 'ae2df936-4f47-4248-a27a-abddf09f1fcd@other-pc')
  // 이 PC 봇은 bot.json 의 얼굴·폴더를 그대로 쓴다
  assert.equal(bots.find((b) => b.name === 'Mail Bot'), mailSeal)
  const view = parsePs(ps)
  assert.deepEqual(view.homes.map((h) => `${h.bot}@${h.hostId}`), [`Remote Bot@${HOST}`, 'Mail Bot@local'])
  assert.equal(view.panes.get(remoteChat.id)?.unread, true)
})

test('다른 PC 봇의 질문·메시지를 서버 표시와 함께 모으고, 그 PC 작업공간을 연다', async () => {
  const remote: Remote = { up: true, delayMs: 0, items: [remoteQuestion], chats: [remoteChat], calls: [] }
  const { host, worker, inbox } = await start(remote)
  const s = await inbox.sync()
  const byBot = s.items.map((n) => `${n.kind} ${n.bot} ${n.server ?? '-'} ${n.workspaceId}`).sort()
  assert.deepEqual(byBot, [
    'message Mail Bot - folder:6fde3371',
    'message Remote Bot other-pc folder:1ecdcaec',
    'question Remote Bot other-pc folder:1ecdcaec'
  ])
  assert.ok(remote.calls.every((c) => c.endsWith('--environment other-pc')))
  const q = s.items.find((n) => n.kind === 'question')!
  assert.equal(q.id, '@other-pc:q:item-r1:ev-r1')
  assert.equal(q.botId, 'ae2df936-4f47-4248-a27a-abddf09f1fcd@other-pc')
  // 얼굴은 동기화를 막지 않고 따로 받아 온다: 받은 뒤에는 그 PC 봇의 마스코트(T1)가 나온다
  assert.ok(inbox.avatarPngFor(q.botId!))
  assert.equal(inbox.faces()[q.botId!], 'mascot:T1|#c5dfb5|||')
  await inbox.sync()
  // 다시 동기화해도 얼굴은 한 번만 받는다
  assert.equal(remote.calls.filter((c) => c.startsWith('looks')).length, 1)
  // 다른 PC 메시지를 누르면 그 PC 의 작업공간을 열고 이 목록에서만 지운다(다른 PC 에는 아무것도 보내지 않는다)
  const m = s.items.find((n) => n.kind === 'message' && n.server)!
  // 다른 PC 봇은 채팅 열기(orca bot chats open --environment)를 부르지 않는다: --focus 가 그 PC 창을 바꾸고 꺼져 있으면 오래 걸린다
  let chatOpens = 0
  assert.deepEqual(await inbox.open(m.id, { chatOnly: true, openChat: async () => (chatOpens++, true) }), { opened: false, chat: false })
  assert.equal(chatOpens, 0)
  assert.ok(inbox.items.some((n) => n.id === m.id))
  assert.deepEqual(await inbox.open(m.id), { opened: true, chat: false })
  assert.deepEqual(host.callsOf('workspace.open').at(-1), { workspaceId: 'folder:1ecdcaec' })
  assert.equal(inbox.items.some((n) => n.id === m.id), false)
  // 질문은 눌러도 남는다
  await inbox.open(q.id)
  assert.ok(inbox.items.some((n) => n.id === q.id))
  // 답하면(다른 PC 에서 Needs you 에서 빠지면) 사라진다
  remote.items = []
  const after = await inbox.sync()
  assert.equal(after.items.some((n) => n.kind === 'question'), false)
  assert.deepEqual(worker.refusals, [])
  await worker.deactivate()
})

test('알림 모두 지우기는 다른 PC 봇 메시지도 지우고, 다시 살아나지 않으며, 다른 PC 질문은 남긴다', async () => {
  const remote: Remote = { up: true, delayMs: 0, items: [remoteQuestion], chats: [remoteChat], calls: [] }
  const { worker, inbox } = await start(remote)
  await inbox.sync()
  assert.ok(inbox.items.some((n) => n.kind === 'message' && n.server))
  const s = await inbox.clearMessages()
  assert.deepEqual(
    s.items.map((n) => n.id),
    ['@other-pc:q:item-r1:ev-r1']
  )
  const again = await inbox.sync()
  assert.deepEqual(
    again.items.map((n) => n.id),
    ['@other-pc:q:item-r1:ev-r1']
  )
  await worker.deactivate()
})

test('얼굴을 받아 둔 뒤 다른 PC 에 새로 만든 봇은 목록에 보이는 즉시 얼굴을 다시 받는다(6시간 기다리지 않음)', async () => {
  const NOLGE = 'f364704e-295b-4c9f-a480-9b2714930871'
  const remote: Remote = { up: true, delayMs: 0, items: [], chats: [], calls: [] }
  // 다시 확인 주기는 길게 두고(캐시가 살아 있는 상태), 목록에 없는 봇이 보이면 바로 받게
  const { worker, inbox } = await start(remote, { ttl: 60 * 60_000, retry: 60 * 60_000, miss: 0 })
  await inbox.sync()
  await wait(20)
  assert.equal(remote.calls.filter((c) => c.startsWith('looks')).length, 1)
  // 다른 PC 에 'Play Bot'를 새로 만든다: bot list 에는 나오지만 받아 둔 얼굴 목록에는 없다
  remote.more = [{ id: NOLGE, name: 'Play Bot', agent: 'claude', server: { name: 'other-pc', on: 'other-pc' } }]
  remote.looks = [
    { id: MALLANG_ID, avatar: 'mascot:T1', avatarColor: '#c5dfb5', png: null },
    { id: NOLGE, avatar: 'mascot:B1', avatarColor: null, png: null }
  ]
  const key = `${NOLGE}@other-pc`
  await inbox.sync()
  await wait(20)
  assert.equal(remote.calls.filter((c) => c.startsWith('looks')).length, 2)
  assert.ok(inbox.avatarPngFor(key))
  assert.equal(inbox.faces()[key], 'mascot:B1||||')
  // 모두 받아 둔 뒤에는 주기 전까지 다시 묻지 않는다
  await inbox.sync()
  await wait(20)
  assert.equal(remote.calls.filter((c) => c.startsWith('looks')).length, 2)
  await worker.deactivate()
})

test('다른 PC 봇이 얼굴을 바꾸면 다음 확인 때 반영하고, rev 와 얼굴 버전이 바뀐다', async () => {
  const remote: Remote = { up: true, delayMs: 0, items: [], chats: [], calls: [] }
  const { worker, inbox } = await start(remote, { ttl: 0, retry: 0, miss: 0 })
  await inbox.sync()
  await wait(20)
  const key = `${MALLANG_ID}@other-pc`
  assert.equal(inbox.faces()[key], 'mascot:T1|#c5dfb5|||')
  const rev = inbox.rev
  // 같은 얼굴이면 다시 받아도 rev 는 그대로
  await inbox.sync()
  await wait(20)
  assert.equal(inbox.rev, rev)
  remote.looks = [{ id: MALLANG_ID, avatar: 'mascot:R3', avatarColor: null, png: null }]
  await inbox.sync()
  await wait(20)
  assert.ok(inbox.rev > rev)
  assert.equal(inbox.faces()[key], 'mascot:R3||||')
  assert.ok(inbox.avatarPngFor(key))
  // 옷만 바꿔도(0.3.5) 버전·그림·rev 가 바뀐다
  const plain = inbox.avatarPngFor(key)!.toString('base64')
  const rev2 = inbox.rev
  remote.looks = [{ id: MALLANG_ID, avatar: 'mascot:R3', avatarColor: null, avatarOutfit: 'tie', avatarRevision: 18, png: null }]
  await inbox.sync()
  await wait(20)
  assert.ok(inbox.rev > rev2)
  assert.equal(inbox.faces()[key], 'mascot:R3||tie|18|')
  assert.notEqual(inbox.avatarPngFor(key)!.toString('base64'), plain)
  await worker.deactivate()
})

test('다른 PC 가 꺼지면 그 PC 질문은 남겨 두고, 이 PC 알림은 그대로 돈다', async () => {
  const remote: Remote = { up: true, delayMs: 0, items: [remoteQuestion], chats: [], calls: [] }
  const { worker, inbox } = await start(remote)
  await inbox.sync()
  remote.up = false
  const s = await inbox.sync()
  assert.ok(s.items.some((n) => n.id === '@other-pc:q:item-r1:ev-r1'))
  assert.ok(s.items.some((n) => n.bot === 'Mail Bot'))
  await worker.deactivate()
})

test('다른 PC 가 느리면 이 PC 알림부터 내고, 늦게 온 결과로 다시 맞춘다', async () => {
  const remote: Remote = { up: true, delayMs: 400, items: [remoteQuestion], chats: [], calls: [] }
  const { worker, inbox } = await start(remote)
  const t0 = Date.now()
  const s = await inbox.sync()
  // 기다림(100ms)만큼만 기다렸다: 이 PC 봇 알림은 나오고 다른 PC 것은 아직
  assert.ok(Date.now() - t0 < 350, `너무 오래 기다림: ${Date.now() - t0}ms`)
  assert.ok(s.items.some((n) => n.bot === 'Mail Bot'))
  assert.equal(s.items.some((n) => n.server), false)
  // 봇 목록이 늦게 오면 다시 동기화하고, 그때 다른 PC 봇 조회가 또 늦으면 한 번 더 — 결국 들어온다
  for (let i = 0; i < 40 && !inbox.items.some((n) => n.server); i++) await wait(100)
  assert.ok(inbox.items.some((n) => n.id === '@other-pc:q:item-r1:ev-r1'))
  await worker.deactivate()
})
