import { assert, test } from 'orca/testing'
import { add, clearMessages, dropAnswered, isWorthNotifying, MAX_NOTICES, remove, unreadCount, type Notice } from './model'

const n = (id: string, kind: Notice['kind'], at = 0, unread = true): Notice => ({
  id,
  kind,
  title: '',
  body: '',
  bot: '봇',
  botId: 'b',
  avatar: '',
  chatId: null,
  workspaceId: null,
  itemNumber: null,
  at,
  unread
})

test('안 읽은 개수: 메시지는 안 읽은 것만, 질문은 읽음이어도 답이 달릴 때까지 센다', () => {
  assert.equal(unreadCount([n('a', 'question'), n('b', 'message', 0, false), n('c', 'message')]), 2)
  assert.equal(unreadCount([n('a', 'question', 0, false), n('b', 'message', 0, false)]), 1)
})

test('알림 모두 지우기는 메시지(읽은 것·다른 PC 것 포함)를 전부 지우고 질문만 남긴다', () => {
  const items = [n('m1', 'message', 3), n('q', 'question', 2), n('@other-pc:m:c:1', 'message', 1, false), n('@other-pc:q:i:e', 'question', 0)]
  const left = clearMessages(items)
  assert.deepEqual(
    left.map((x) => x.id),
    ['q', '@other-pc:q:i:e']
  )
  assert.ok(left.every((x) => x.unread))
  assert.deepEqual(clearMessages([]), [])
})

test('질문은 지우기로 바뀌지 않고, 메시지는 지우면 없어진다', () => {
  const items = [n('q', 'question'), n('m', 'message')]
  assert.deepEqual(
    remove(items, 'q').map((x) => x.id),
    ['q', 'm']
  )
  assert.deepEqual(
    remove(items, 'm').map((x) => x.id),
    ['q']
  )
})

test('같은 id 는 한 번만, 최신이 앞, 최근 200개만', () => {
  let items: Notice[] = []
  for (let i = 0; i < MAX_NOTICES + 5; i++) items = add(items, n(String(i), 'message', i))
  items = add(items, n('100', 'message', 999))
  assert.equal(items.length, MAX_NOTICES)
  assert.equal(items.filter((x) => x.id === '100').length, 1)
  assert.equal(items[0].id, String(MAX_NOTICES + 4))
})

test('답한 질문만 지운다', () => {
  const items = [n('q1', 'question'), n('q2', 'question'), n('m', 'message')]
  assert.deepEqual(
    dropAnswered(items, new Set(['q2'])).map((x) => x.id),
    ['q2', 'm']
  )
})

test('NO_REPLY 와 빈 말은 알리지 않는다', () => {
  assert.equal(isWorthNotifying('NO_REPLY'), false)
  assert.equal(isWorthNotifying('  '), false)
  assert.equal(isWorthNotifying(null), false)
  assert.equal(isWorthNotifying('브리핑'), true)
})
