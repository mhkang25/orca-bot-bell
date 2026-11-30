// 봇 읽기: bot.json -> 얼굴, pane -> chat id.
import { assert, test } from 'orca/testing'
import { mkdirSync, mkdtempSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { avatarAsset, chatIdOfPane, readBots } from './bots'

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
