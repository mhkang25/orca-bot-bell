// 알림 목록의 순수 로직. 워커·패널·테스트가 함께 쓴다. Orca 호출은 없다.
//
// 알림은 두 가지뿐이다(요청, 2026-11-27).
//  - question: 봇이 사용자에게 물은 것. 봇 항목이 Needs you 이고 질문이 걸려 있을 때. 답하면 자동으로 사라진다.
//              답이 달리기 전에는 읽음 처리하거나 지울 수 없고, 늘 개수에 든다(unread 가 늘 true).
//  - message:  봇이 사용자에게 보낸 메시지(아침 브리핑, 메일 알림, 사용량 보고 등). 누르면 읽고 사라진다.
//              '알림 모두 지우기'를 누르면 메시지만 한꺼번에 사라진다(0.3.2).

export type Kind = 'question' | 'message'

export type Notice = {
  /**
   * 같은 알림을 두 번 만들지 않게 하는 열쇠. question: q:<item uid>:<event>, message: m:<chat id>:<시각>.
   * 다른 PC 봇이면 앞에 '@<서버>:' 가 붙는다.
   */
  id: string
  kind: Kind
  /** question: 항목 제목, message: 채팅 제목(Home 등). */
  title: string
  /** 질문 내용이나 메시지 본문(앞부분). */
  body: string
  bot: string
  /** 봇 열쇠. 이 PC 봇은 봇 id, 다른 PC 봇은 '<봇 id>@<서버>'. */
  botId: string | null
  /** 봇이 있는 페어링된 Orca 서버 이름(위젯에 '· other-pc' 처럼 작게 보인다). 이 PC 봇이면 null. */
  server?: string | null
  /** 패널이 그릴 플러그인 안 이미지(assets/…png). 없으면 ''. */
  avatar: string
  chatId: string | null
  /** workspace.open 에 넘길 봇 홈 작업공간 id. */
  workspaceId: string | null
  /** question 일 때 항목 번호. */
  itemNumber: number | null
  at: number
  unread: boolean
}

/** 워커가 위젯에 내주는 목록. */
export type InboxState = { items: Notice[] }

/** 사용자 설정(위젯 오른쪽 클릭 메뉴에서 바꾼다). */
export type InboxSettings = { autoClearRead: boolean }

/**
 * 목록 상한(0.5.0 에서 200 -> 300). 넘치면 오래된 메시지부터 지운다. 답하지 않은 질문은 세기는 하되
 * 지우지 않는다(질문만으로 넘쳐도 다 남긴다. 0.4.0 까지는 최신 개수만 남겨 오래된 미해결 질문도 잘려 나갔다).
 */
export const MAX_NOTICES = 300
export const BODY_MAX = 600

/** 답이나 확인이 필요한가. 질문은 답이 달릴 때까지 늘 그렇다. */
export function needsAttention(n: Notice): boolean {
  return n.kind === 'question' || n.unread
}

/** 배지 숫자와 '남은 알림' 깜빡임의 기준. */
export function unreadCount(items: readonly Notice[]): number {
  return items.filter(needsAttention).length
}

/** 새 알림을 시각 순(최신 먼저)으로 넣고 최대 개수를 넘는 오래된 것을 버린다. 같은 id 는 넣지 않는다. */
export function add(items: readonly Notice[], n: Notice): Notice[] {
  if (items.some((x) => x.id === n.id)) return [...items]
  return trim([...items, n])
}

/** 최신 먼저로 두고, MAX_NOTICES 를 넘으면 가장 오래된 메시지부터 지운다. 질문은 지우지 않는다. */
export function trim(items: readonly Notice[], max = MAX_NOTICES): Notice[] {
  const sorted = [...items].sort((a, b) => b.at - a.at)
  let over = sorted.length - max
  if (over <= 0) return sorted
  const out: Notice[] = []
  for (let i = sorted.length - 1; i >= 0; i--) {
    const n = sorted[i]
    if (over > 0 && n.kind === 'message') {
      over--
      continue
    }
    out.push(n)
  }
  return out.reverse()
}

/** 지금 열려 있는 질문 id 목록에 없는 question 알림을 지운다(사용자가 답한 것). */
export function dropAnswered(items: readonly Notice[], openQuestionIds: ReadonlySet<string>): Notice[] {
  return items.filter((n) => n.kind !== 'question' || openQuestionIds.has(n.id))
}

/** 메시지만 지운다. 질문은 답이 달려야 사라진다. */
export function remove(items: readonly Notice[], id: string): Notice[] {
  return items.filter((n) => n.id !== id || n.kind === 'question')
}

/**
 * '알림 모두 지우기'(예전 '모두 읽음'): 메시지는 전부 지우고 질문만 남긴다(요청, 2026-11-27).
 * 질문은 답이 달려야 사라지고, 늘 안 읽음이라 따로 읽음 처리할 것이 없다.
 */
export function clearMessages(items: readonly Notice[]): Notice[] {
  return items.filter((n) => n.kind === 'question')
}

/** 메시지 본문으로 쓸 만한가. 봇이 할 말이 없을 때 남기는 NO_REPLY 등은 뺀다. */
export function isWorthNotifying(text: string | null | undefined): text is string {
  if (!text) return false
  const t = text.trim()
  if (t.length === 0) return false
  if (/^NO_REPLY\b/i.test(t)) return false
  return true
}

export function clip(text: string, max = BODY_MAX): string {
  const t = text.trim()
  return t.length > max ? `${t.slice(0, max - 1)}…` : t
}

/** 저장소에서 읽은 값이 알림 배열 모양인지 거른다(예전 형식은 버린다). */
export function sanitize(value: unknown): Notice[] {
  if (!Array.isArray(value)) return []
  const list = value
    .filter(
      (v): v is Notice =>
        !!v &&
        typeof v === 'object' &&
        typeof (v as Notice).id === 'string' &&
        ((v as Notice).kind === 'question' || (v as Notice).kind === 'message')
    )
    // 예전에 읽음으로 바뀐 미해결 질문도 다시 개수에 들게 한다
    .map((n) => (n.kind === 'question' && !n.unread ? { ...n, unread: true } : n))
  return trim(list)
}
