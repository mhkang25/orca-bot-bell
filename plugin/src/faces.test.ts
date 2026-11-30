// 봇 얼굴: Orca 처럼 타일 색·옷까지 그리고, 얼굴을 그리는 값이 바뀌면 버전이 바뀌는지. 봇 이름이 바뀌면 알림 이름도.
import { assert, mockHost, mountWorker, test } from 'orca/testing'
import type { OrcaWorkerApi } from 'orca/worker'
import * as main from './worker'
import { DEFAULT_TILE_COLOR, faceVersion, isDarkTile, mascotFace, type BotChat, type BotInfo, type BotReader, type ChatPane } from './bots'
import { decodePng, encodePng, over, solid } from './png'

process.env.ORCA_INBOX_BRIDGE = 'off'
process.env.ORCA_INBOX_CLI = 'off'

const pixel = (png: Buffer, x: number, y: number) => {
  const img = decodePng(png)!
  const i = (y * img.width + x) * 4
  return [...img.data.slice(i, i + 4)]
}

test('PNG 를 읽고 쓰고 겹친다', () => {
  const a = solid(4, 3, '#102030')
  const half = solid(2, 2, '#ffffff')
  for (let i = 3; i < half.data.length; i += 4) half.data[i] = 128
  over(a, half, 3, 2)
  const back = decodePng(encodePng(a))!
  assert.equal(back.width, 4)
  assert.equal(back.height, 3)
  assert.deepEqual([...back.data.slice(0, 4)], [0x10, 0x20, 0x30, 255])
  // (3,2) 은 반투명 흰색이 겹쳐 밝아지고, 밖으로 나간 부분은 버린다
  const i = (2 * 4 + 3) * 4
  assert.ok(back.data[i] > 0x80 && back.data[i + 3] === 255)
})

test('마스코트 얼굴은 타일 색 배경에 옷까지 그린다(Orca 와 같은 순서)', () => {
  const plain = mascotFace('H2', null, null)!
  const dressed = mascotFace('H2', null, 'night-shift')!
  assert.ok(plain && dressed)
  assert.equal(decodePng(plain)!.width, 128)
  // 구석은 타일 색(색이 없으면 Orca 기본 하늘색)
  const sky = DEFAULT_TILE_COLOR
  assert.deepEqual(pixel(plain, 0, 0), [Number.parseInt(sky.slice(1, 3), 16), Number.parseInt(sky.slice(3, 5), 16), Number.parseInt(sky.slice(5, 7), 16), 255])
  assert.deepEqual(pixel(mascotFace('H2', '#c5dfb5', null)!, 0, 0), [0xc5, 0xdf, 0xb5, 255])
  // 옷을 입으면 그림이 달라진다
  assert.notEqual(plain.toString('base64'), dressed.toString('base64'))
  // 모르는 옷(Orca 가 나중에 넣은 것)은 옷 없이
  assert.equal(mascotFace('H2', null, 'space-suit')!.toString('base64'), plain.toString('base64'))
  // 어두운 타일은 Orca 와 같은 기준으로 가린다
  assert.equal(isDarkTile('#1f2126'), true)
  assert.equal(isDarkTile('#c5dfb5'), false)
  assert.equal(mascotFace('../x', null, null), null)
})

test('얼굴 버전에는 avatar·색·옷·avatarRevision·사진이 모두 든다', () => {
  const b: BotInfo = { id: 'b', name: 'n', agent: '', avatar: 'mascot:H2', avatarColor: null, dir: '', server: null, hostId: 'local' }
  const v = new Set([
    faceVersion(b),
    faceVersion({ ...b, avatar: 'mascot:H1' }),
    faceVersion({ ...b, avatarColor: '#c5dfb5' }),
    faceVersion({ ...b, avatarOutfit: 'night-shift' }),
    faceVersion({ ...b, avatarRevision: 9 }),
    faceVersion(b, 'photo-hash')
  ])
  assert.equal(v.size, 6)
})

test('이 PC 봇이 옷을 바꾸면 얼굴 버전과 그림이 곧바로 바뀌고, 이름을 바꾸면 이미 있는 알림 이름도 바뀐다', async () => {
  const bot: BotInfo = { id: 'ce817151', name: 'Mail Bot', agent: 'claude', avatar: 'mascot:H2', avatarColor: null, dir: '', server: null, hostId: 'local' }
  const chat: BotChat = { id: 'home-1', title: 'Home', lastActivityAt: 1000, lastSaid: '아침 메일 브리핑', home: true, closed: false }
  const panes = new Map<string, ChatPane>([['home-1', { state: 'done', unread: true, listed: true }]])
  const reader: BotReader = {
    bots: async () => [bot],
    localBots: () => [{ ...bot }],
    needsYou: async () => [],
    chats: async () => [chat],
    chatPanes: async () => ({ panes, homes: [] }),
    looks: async () => null
  }
  const host = mockHost({ results: { 'workspace.list': { workspaces: [], truncated: false } } })
  let inbox: main.Inbox | undefined
  const worker = await mountWorker(
    { default: async (o: OrcaWorkerApi) => void (inbox = await main.activateWith(o, reader)), deactivate: main.deactivate } as never,
    { host }
  )
  const s = await inbox!.sync()
  assert.equal(s.items[0].bot, 'Mail Bot')
  const before = inbox!.faces()['ce817151']
  const pngBefore = inbox!.avatarPngFor('ce817151')!.toString('base64')
  // bot.json 을 고친 것처럼: 옷과 avatarRevision, 이름
  bot.avatarOutfit = 'night-shift'
  bot.avatarRevision = 9
  bot.name = 'Helper Bot'
  assert.notEqual(inbox!.faces()['ce817151'], before)
  assert.notEqual(inbox!.avatarPngFor('ce817151')!.toString('base64'), pngBefore)
  const after = await inbox!.sync()
  assert.equal(after.items[0].bot, 'Helper Bot')
  await worker.deactivate()
})
