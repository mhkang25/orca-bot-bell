// 실제 Orca CLI 로 읽어 보는 시험. ORCA_INBOX_LIVE=1 일 때만 돈다(읽기 전용 명령만 쓴다).
//   ORCA_INBOX_LIVE=1 orca plugin test .
// 페어링된 PC 가 있으면 그 PC 봇이 server 와 함께 나오고, --environment 로 질문·채팅을 읽을 수 있어야 한다.
import { assert, mockHost, mountWorker, test } from 'orca/testing'
import type { OrcaWorkerApi } from 'orca/worker'
import * as main from './worker'
import { cliReader, lastCliError } from './bots'

const live = process.env.ORCA_INBOX_LIVE === '1'

test('실제 CLI: 봇 목록, 다른 PC 봇 조회, 워커 동기화 (ORCA_INBOX_LIVE=1 일 때만)', async () => {
  if (!live) return
  process.env.ORCA_INBOX_CLI = 'on'
  process.env.ORCA_INBOX_BRIDGE = 'off'
  const reader = cliReader()
  const bots = await reader.bots()
  assert.ok(bots, `bot list 실패: ${lastCliError}`)
  const remote = bots.filter((b) => b.server)
  console.log(`봇 ${bots.length}개, 다른 PC 봇: ${remote.map((b) => `${b.name}@${b.server} (${b.hostId})`).join(', ') || '없음'}`)
  for (const bot of remote) {
    const t0 = Date.now()
    const [items, chats] = await Promise.all([reader.needsYou(bot), reader.chats(bot)])
    console.log(`  ${bot.name}@${bot.server}: 질문 ${items?.length ?? '실패'}, 채팅 ${chats?.length ?? '실패'} (${Date.now() - t0}ms)`)
    assert.ok(items && chats, `다른 PC 조회 실패: ${lastCliError}`)
    const looks = await reader.looks(bot.server!)
    const look = looks?.find((l) => l.id === bot.id)
    console.log(`  ${bot.name}@${bot.server} 얼굴: ${look ? `${look.avatar} ${look.avatarColor ?? ''} png=${look.png ? look.png.length : 'null'}` : `실패 ${lastCliError}`}`)
    assert.ok(look, `다른 PC 봇 얼굴을 못 읽음: ${lastCliError}`)
  }
  const view = await reader.chatPanes()
  assert.ok(view)
  console.log(`  ps: 채팅 ${view.panes.size}개, 봇 홈 ${view.homes.map((h) => `${h.bot}@${h.hostId}`).join(', ')}`)

  // 워커에 그대로 넣어 본다(workspace.list 는 ps 의 봇 홈으로 흉내)
  const workspaces = view.homes.map((h, i) => ({ id: `ws-${i}`, kind: 'folder', name: h.bot, path: h.path, branch: null, hostId: h.hostId }))
  const host = mockHost({ results: { 'workspace.list': { workspaces, truncated: false } } })
  let inbox: main.Inbox | undefined
  const worker = await mountWorker(
    {
      default: async (orca: OrcaWorkerApi) => {
        inbox = await main.activateWith(orca, reader)
      },
      deactivate: main.deactivate
    } as never,
    { host }
  )
  const s = await inbox!.sync()
  for (const n of s.items) console.log(`  [${n.kind}] ${n.bot}${n.server ? ` · ${n.server}` : ''} ${n.workspaceId ?? '(작업공간 없음)'} ${n.title}`)
  for (const n of s.items.filter((x) => x.server)) assert.ok(n.workspaceId, `${n.bot}@${n.server} 작업공간을 못 찾음`)
  await worker.deactivate()
})
