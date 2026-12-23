// 봇 읽기: bot.json -> 얼굴, pane -> chat id.
import { assert, test } from 'orca/testing'
import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { avatarAsset, chatIdOfPane, openBotChat, readBots, Slots, takeCliError } from './bots'

test('bot.json 을 읽고 마스코트는 플러그인 사본을 가리킨다', () => {
  const root = mkdtempSync(join(tmpdir(), 'inbox-bots-'))
  mkdirSync(join(root, 'bot-2'))
  writeFileSync(join(root, 'bot-2', 'bot.json'), '﻿' + JSON.stringify({ id: 'b2', name: 'Helper Bot', avatar: 'mascot:H2' }))
  mkdirSync(join(root, 'ops'))
  writeFileSync(join(root, 'ops', 'bot.json'), JSON.stringify({ id: 'b3', name: 'Ops Bot', avatar: 'upload:x' }))
  mkdirSync(join(root, 'group-bot'))
  const bots = readBots(root)
  assert.deepEqual(bots.map((b) => b.name).sort(), ['Helper Bot', 'Ops Bot'])
  assert.equal(avatarAsset(bots.find((b) => b.id === 'b2') ?? null), 'assets/mascots/H2.png')
  assert.equal(avatarAsset(bots.find((b) => b.id === 'b3') ?? null), '')
  assert.equal(avatarAsset(null), '')
})

test('채팅 pane 에서 chat id 를 뽑는다', () => {
  assert.equal(chatIdOfPane('structured-agent-session-0839cf2a-411a:e2e8580c'), '0839cf2a-411a')
  assert.equal(chatIdOfPane('structured-agent-session-bot-group-member-d3a2:39dd'), 'bot-group-member-d3a2')
  assert.equal(chatIdOfPane('1738a008-2473:57d06dde'), null)
})

/** 가짜 orca CLI: 받은 인자를 적고, 정한 JSON 을 내거나(답) 응답 없이 매달린다(null). */
function fakeCli(answer: object | null) {
  const dir = mkdtempSync(join(tmpdir(), 'inbox-fake-cli-'))
  const script = join(dir, 'cli.js')
  const seen = join(dir, 'args.json')
  writeFileSync(
    script,
    `require('fs').writeFileSync(${JSON.stringify(seen)}, JSON.stringify(process.argv.slice(2)));` +
      (answer ? `console.log(${JSON.stringify(JSON.stringify(answer))}); process.exitCode = ${'ok' in answer && answer.ok ? 0 : 1}` : 'setTimeout(() => {}, 30000)')
  )
  return { cli: { file: process.execPath, prefix: [script] }, args: () => JSON.parse(readFileSync(seen, 'utf8')) as string[] }
}

async function withCliOn<T>(run: () => Promise<T>): Promise<T> {
  const before = process.env.ORCA_INBOX_CLI
  process.env.ORCA_INBOX_CLI = 'on'
  takeCliError()
  try {
    return await run()
  } finally {
    if (before === undefined) delete process.env.ORCA_INBOX_CLI
    else process.env.ORCA_INBOX_CLI = before
  }
}

test('채팅 열기: 살아 있는 채팅은 --focus 로 열고 true', async () => {
  const f = fakeCli({ ok: true, result: { chatId: 'c1', focused: true } })
  assert.equal(await withCliOn(() => openBotChat('c1', 'Helper Bot', 20000, f.cli)), true)
  assert.deepEqual(f.args(), ['bot', 'chats', 'open', 'chat:c1', '--bot', 'Helper Bot', '--focus', '--json'])
})

test('채팅 열기: 없어진 채팅(has no chat)이면 false 이고 까닭이 남는다', async () => {
  const f = fakeCli({ ok: false, error: { code: 'not_found', message: 'Helper Bot has no chat c1.' } })
  assert.equal(await withCliOn(() => openBotChat('c1', 'Helper Bot', 20000, f.cli)), false)
  assert.match(takeCliError(), /has no chat c1/)
})

test('채팅 열기: 응답이 없으면 시간 한도에서 끊고 false, CLI 를 못 띄워도 false', async () => {
  const f = fakeCli(null)
  const startedAt = Date.now()
  assert.equal(await withCliOn(() => openBotChat('c1', 'Helper Bot', 700, f.cli)), false)
  assert.ok(Date.now() - startedAt < 10000)
  assert.equal(await withCliOn(() => openBotChat('c1', 'Helper Bot', 700, { file: join(tmpdir(), 'no-such-orca.exe'), prefix: [] })), false)
})

test('CLI 자리: 정한 수까지만 같이 돌고, 하나가 실패해도 나머지는 모두 돈다', async () => {
  const slots = new Slots(2)
  let now = 0
  let peak = 0
  const job = (i: number) => async () => {
    peak = Math.max(peak, ++now)
    await new Promise((r) => setTimeout(r, 5))
    now--
    if (i === 1) throw new Error('x')
    return i
  }
  const done = await Promise.allSettled([0, 1, 2, 3, 4].map((i) => slots.run(job(i))))
  assert.equal(peak, 2)
  assert.deepEqual(done.map((d) => d.status), ['fulfilled', 'rejected', 'fulfilled', 'fulfilled', 'fulfilled'])
  // 다 끝난 뒤에도 자리가 남아 있다
  assert.equal(await slots.run(async () => 'ok'), 'ok')
})
