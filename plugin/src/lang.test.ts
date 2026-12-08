// 0.5.0: 화면 언어 규칙 시험.
// 위젯은 BOTBELL_LANG(ko… 면 한국어)이 있으면 그것을, 없으면 Windows 표시 언어가 한국어일 때만 한국어, 나머지는 영어로 보인다(widget/BotBell/L.cs).
// 그러려면 화면에 나가는 문구는 모두 L.T(한국어, 영어)를 거쳐야 하고, 영어 쪽에 한글이 섞이면 안 된다.
// 플러그인이 Orca 화면에 내는 글(상태 표시줄·매니페스트)은 영어만 쓴다.
import { assert, test } from 'orca/testing'
import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'

const HANGUL = /[ᄀ-ᇿ㄰-㆏가-힯]/
const pluginRoot = process.cwd().endsWith('src') ? join(process.cwd(), '..') : process.cwd()
const widgetDir = join(pluginRoot, '..', 'widget', 'BotBell')
const hasWidget = existsSync(join(widgetDir, 'L.cs'))

/** C# 한 줄에서 // 주석을 뗀 뒤, 그 안의 문자열 글자들을 꺼낸다. */
function csStrings(line: string): string[] {
  const out: string[] = []
  let i = 0
  while (i < line.length) {
    const c = line[i]
    if (c === '/' && line[i + 1] === '/') break
    if (c === "'") {
      // 문자 하나('x', '\n')
      const end = line.indexOf("'", i + (line[i + 1] === '\\' ? 3 : 2))
      i = end < 0 ? line.length : end + 1
      continue
    }
    if (c === '"') {
      let j = i + 1
      let text = ''
      while (j < line.length && line[j] !== '"') {
        if (line[j] === '\\') { text += line[j + 1] ?? ''; j += 2; continue }
        text += line[j]
        j++
      }
      out.push(text)
      i = j + 1
      continue
    }
    i++
  }
  return out
}

function readText(path: string): string {
  return readFileSync(path, 'utf8').replace(/^﻿/, '')
}

test('위젯: L.cs 밖의 코드에는 한글 문자열이 없다(화면 문구는 모두 L 을 거친다)', () => {
  if (hasWidget === false) return
  const bad: string[] = []
  for (const name of readdirSync(widgetDir).filter((f) => f.endsWith('.cs') && f !== 'L.cs')) {
    readText(join(widgetDir, name)).split(/\r?\n/).forEach((line, k) => {
      for (const s of csStrings(line)) if (HANGUL.test(s)) bad.push(`${name}:${k + 1} "${s}"`)
    })
  }
  assert.deepEqual(bad, [])
})

test('위젯: L.T(한국어, 영어)의 영어 쪽에는 한글이 없고 비어 있지 않다', () => {
  if (hasWidget === false) return
  const src = readText(join(widgetDir, 'L.cs'))
  const calls = [...src.matchAll(/\bT\(\s*"((?:[^"\\]|\\.)*)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\)/g)]
  // T( 로 부르는 곳이 모두 위 모양으로 잡혀야 한다(빠진 것이 없게)
  const uses = [...src.matchAll(/=>\s*T\(/g)].length
  assert.equal(calls.length, uses)
  assert.ok(calls.length >= 30)
  for (const [, ko, en] of calls) {
    assert.ok(en.trim().length > 0, `영어가 빈 문구: ${ko}`)
    assert.equal(HANGUL.test(en), false, `영어 쪽에 한글: ${en}`)
  }
  // Ko ? $"…" : $"…" 모양(숫자가 들어가는 문구)도 영어 쪽을 본다
  for (const [, en] of src.matchAll(/Ko \? \$?"(?:[^"\\]|\\.)*" : \$?"((?:[^"\\]|\\.)*)"/g)) {
    assert.equal(HANGUL.test(en), false, `영어 쪽에 한글: ${en}`)
  }
})

test('위젯: L.cs 의 언어 규칙 — BOTBELL_LANG 이 먼저, 없으면 Windows 표시 언어가 ko 일 때만 한국어', () => {
  if (hasWidget === false) return
  const src = readText(join(widgetDir, 'L.cs')).replace(/\s+/g, ' ')
  assert.ok(src.includes('Environment.GetEnvironmentVariable("BOTBELL_LANG")'))
  assert.ok(src.includes('forced.StartsWith("ko", StringComparison.OrdinalIgnoreCase)'))
  assert.ok(src.includes('CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ko"'))
})

test('위젯: XAML 에는 한글 글자가 없다(주석 빼고). 문구는 {x:Static local:L.…} 로 넣는다', () => {
  if (hasWidget === false) return
  const bad: string[] = []
  for (const name of readdirSync(widgetDir).filter((f) => f.endsWith('.xaml'))) {
    const text = readText(join(widgetDir, name)).replace(/<!--[\s\S]*?-->/g, '')
    text.split(/\r?\n/).forEach((line, k) => { if (HANGUL.test(line)) bad.push(`${name}:${k + 1} ${line.trim()}`) })
  }
  assert.deepEqual(bad, [])
})

test('플러그인: 매니페스트(설명·상태 표시줄·그림 설명)는 영어만 쓴다', () => {
  const manifest = JSON.parse(readText(join(pluginRoot, 'orca-plugin.json')))
  const texts: string[] = [manifest.name, manifest.description]
  for (const item of manifest.contributes?.statusBarItems ?? []) texts.push(item.text, item.tooltip)
  if (manifest.cover) texts.push(manifest.cover.alt)
  for (const shot of manifest.screenshots ?? []) texts.push(shot.alt, shot.caption ?? '')
  for (const t of texts) assert.equal(HANGUL.test(t), false, `한글이 섞임: ${t}`)
  assert.ok(/English and Korean/.test(manifest.description))
})

test('플러그인: 상태 표시줄 글과 툴팁, 채팅 이름 대신 쓰는 말은 영어다', () => {
  const src = readText(join(pluginRoot, 'src', 'worker.ts')).split(/\r?\n/)
  const lines = src.filter((l) => /const (text|tooltip) = `|chat\.home \? 'Home' : 'Chat'/.test(l))
  assert.equal(lines.length, 3)
  for (const l of lines) assert.equal(HANGUL.test(l.replace(/\/\/.*$/, '')), false, l)
})
