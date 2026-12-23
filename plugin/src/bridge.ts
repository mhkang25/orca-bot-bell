// 떠 있는 종 위젯과의 연결. 127.0.0.1 에만 HTTP 를 열고, 포트와 토큰을
// %LOCALAPPDATA%\OrcaInbox\endpoint.json 에 적는다. 위젯은 그 파일을 읽고 토큰을 헤더에 실어 부른다.
//
// GET  /api/state                 -> { rev, unread, items, faces }  (faces: 봇 열쇠 -> 얼굴 버전, 0.3.4)
// GET  /api/avatar?bot=<botId>    -> 봇 얼굴 PNG
// POST /api/open      { id, chatOnly? } -> { opened, chat }  (chat: 알림을 보낸 채팅을 열었는지. chatOnly 면 작업공간으로 대신 열지 않는다, 0.5.3)
// POST /api/remove    { id }       -> state
// POST /api/clear                  -> state (메시지 전부 지우기, 질문은 남김. 0.3.1 위젯의 /api/markAll 도 같은 뜻)
// POST /api/refresh                -> state (봇들을 지금 다시 읽음)
// POST /api/settings  { autoClearRead } -> state (0.5.0. state 에도 settings 가 실린다)
import { randomBytes } from 'node:crypto'
import { mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs'
import { createServer, type IncomingMessage, type Server, type ServerResponse } from 'node:http'
import { homedir } from 'node:os'
import { join } from 'node:path'
import { unreadCount, type Notice } from './model'

export type BridgeTarget = {
  readonly items: Notice[]
  readonly rev: number
  open(id: string, opts?: { chatOnly?: boolean }): Promise<{ opened: boolean; chat?: boolean }>
  remove(id: string): Promise<unknown>
  clearMessages(): Promise<unknown>
  sync(): Promise<unknown>
  /** 봇 얼굴 PNG. 없으면 null. */
  avatarPngFor(botId: string): Buffer | null
  /** 봇 열쇠 -> 얼굴 버전. 바뀌면 위젯이 얼굴을 다시 받는다. */
  faces?(): Record<string, string>
  readonly settings?: { autoClearRead: boolean }
  setSettings?(patch: { autoClearRead?: boolean }): Promise<unknown>
}

export type Bridge = { port: number; token: string; file: string; close(): Promise<void> }

export type Endpoint = { port: number; token: string; pid: number; startedAt: number }

export const PORTS = [47823, 47824, 47825, 47826, 47827]

export function endpointDir(): string {
  if (process.env.ORCA_INBOX_DIR) return process.env.ORCA_INBOX_DIR
  const base = process.env.LOCALAPPDATA || join(homedir(), 'AppData', 'Local')
  return join(base, 'OrcaInbox')
}

function readEndpoint(file: string): Endpoint | null {
  try {
    const v = JSON.parse(readFileSync(file, 'utf8')) as Endpoint
    return typeof v.port === 'number' && typeof v.token === 'string' ? v : null
  } catch {
    return null
  }
}

function alive(pid: number): boolean {
  if (!pid || pid === process.pid) return false
  try {
    process.kill(pid, 0)
    return true
  } catch {
    return false
  }
}

function listen(server: Server, ports: readonly number[]): Promise<number> {
  return new Promise((resolve, reject) => {
    const tryAt = (i: number) => {
      if (i >= ports.length) return reject(new Error('빈 포트가 없습니다'))
      const onError = (e: NodeJS.ErrnoException) => {
        server.off('listening', onListening)
        if (e.code === 'EADDRINUSE' || e.code === 'EACCES') tryAt(i + 1)
        else reject(e)
      }
      const onListening = () => {
        server.off('error', onError)
        const addr = server.address()
        resolve(typeof addr === 'object' && addr ? addr.port : ports[i])
      }
      server.once('error', onError)
      server.once('listening', onListening)
      server.listen(ports[i], '127.0.0.1')
    }
    tryAt(0)
  })
}

async function body(req: IncomingMessage): Promise<Record<string, unknown>> {
  let raw = ''
  for await (const chunk of req) {
    raw += chunk
    if (raw.length > 64 * 1024) throw new Error('too large')
  }
  if (!raw) return {}
  const v = JSON.parse(raw)
  return v && typeof v === 'object' ? (v as Record<string, unknown>) : {}
}

function send(res: ServerResponse, status: number, value: unknown): void {
  const text = JSON.stringify(value)
  res.writeHead(status, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' })
  res.end(text)
}

/**
 * 위젯용 서버를 연다. 살아 있는 다른 워커(설치본과 개발본이 같이 도는 경우 등)가 이미 파일을
 * 갖고 있으면 열지 않고 null 을 준다.
 */
export async function startBridge(
  target: BridgeTarget,
  log: (m: string) => void,
  options: { ports?: readonly number[]; onPoll?: () => void } = {}
): Promise<Bridge | null> {
  if (process.env.ORCA_INBOX_BRIDGE === 'off') return null
  const dir = endpointDir()
  const file = join(dir, 'endpoint.json')
  const existing = readEndpoint(file)
  if (existing && alive(existing.pid)) {
    log(`위젯 연결은 다른 워커(pid ${existing.pid})가 맡고 있어 열지 않습니다.`)
    return null
  }

  const token = randomBytes(24).toString('hex')
  const state = () => ({ rev: target.rev, unread: unreadCount(target.items), items: target.items, faces: target.faces?.() ?? {}, settings: target.settings ?? null })

  const server = createServer(async (req, res) => {
    try {
      if (req.headers['x-orca-inbox-token'] !== token) return send(res, 401, { error: 'token' })
      const url = new URL(req.url ?? '/', 'http://127.0.0.1')
      if (req.method === 'GET' && url.pathname === '/api/state') {
        options.onPoll?.()
        return send(res, 200, state())
      }
      if (req.method === 'GET' && url.pathname === '/api/avatar') {
        const png = target.avatarPngFor(url.searchParams.get('bot') ?? '')
        if (!png) return send(res, 404, { error: 'no_avatar' })
        res.writeHead(200, { 'content-type': 'image/png', 'cache-control': 'no-store' })
        return res.end(png)
      }
      if (req.method !== 'POST') return send(res, 404, { error: 'not_found' })
      const b = await body(req)
      const id = typeof b.id === 'string' ? b.id : ''
      switch (url.pathname) {
        case '/api/open':
          return send(res, 200, await target.open(id, { chatOnly: b.chatOnly === true }))
        case '/api/remove':
          await target.remove(id)
          return send(res, 200, state())
        case '/api/clear':
        case '/api/markAll':
          await target.clearMessages()
          return send(res, 200, state())
        case '/api/settings':
          if (typeof b.autoClearRead === 'boolean') await target.setSettings?.({ autoClearRead: b.autoClearRead })
          return send(res, 200, state())
        case '/api/refresh':
          await target.sync()
          return send(res, 200, state())
        default:
          return send(res, 404, { error: 'not_found' })
      }
    } catch (e) {
      send(res, 500, { error: String(e) })
    }
  })

  const port = await listen(server, options.ports ?? PORTS)
  mkdirSync(dir, { recursive: true })
  const endpoint: Endpoint = { port, token, pid: process.pid, startedAt: Date.now() }
  const tmp = `${file}.${process.pid}.tmp`
  writeFileSync(tmp, JSON.stringify(endpoint, null, 2), 'utf8')
  renameSync(tmp, file)
  log(`위젯 연결: http://127.0.0.1:${port} (${file})`)

  return {
    port,
    token,
    file,
    close: () =>
      new Promise<void>((resolve) => {
        const mine = readEndpoint(file)
        if (mine && mine.token === token) rmSync(file, { force: true })
        server.close(() => resolve())
        server.closeAllConnections?.()
      })
  }
}
