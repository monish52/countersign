import { expect, type Page, test } from '@playwright/test'
import { signIn } from './helpers'

// Faults a person would notice at once. Every page is opened at three sizes.

const sizes = { desktop: [1360, 860], tablet: [820, 1100], phone: [390, 844] } as const

async function pages(page: Page) {
  const token = await page.evaluate(() => sessionStorage.getItem('token'))
  const samples = (await (await page.request.get('/api/samples', { headers: { authorization: `Bearer ${token}` } })).json()) as {
    id: string
    methodId: string
    status: string
  }[]
  // One sample for each kind of test and status, so every layout is seen.
  const kinds = [...new Map(samples.map((s) => [`${s.methodId}-${s.status}`, s])).values()]
  return [
    '/',
    '/bench',
    '/samples',
    '/review',
    '/boxes',
    '/audit',
    '/report',
    ...kinds.map((s) => `/samples/${s.id}`),
    ...kinds.filter((s) => ['waiting', 'testing'].includes(s.status)).map((s) => `/bench/${s.id}`),
  ]
}

/** Text too faint to read against what is behind it (the 4.5 to 1 rule), and buttons with no name. */
const unreadable = (page: Page) =>
  page.evaluate(() => {
    const pen = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!
    const rgba = (color: string) => {
      pen.clearRect(0, 0, 1, 1)
      pen.fillStyle = color
      pen.fillRect(0, 0, 1, 1)
      const [r, g, b, a] = pen.getImageData(0, 0, 1, 1).data
      return [r, g, b, a / 255]
    }
    const over = (top: number[], under: number[]) => [0, 1, 2].map((i) => top[i] * top[3] + under[i] * (1 - top[3])).concat(1)
    const behind = (el: Element | null): number[] | null => {
      if (!el) return [255, 255, 255, 1]
      const style = getComputedStyle(el)
      if (style.backgroundImage !== 'none') return null // a picture: not for this check
      const own = rgba(style.backgroundColor)
      if (own[3] === 1) return own
      const below = behind(el.parentElement)
      return below && over(own, below)
    }
    const light = (c: number[]) => {
      const [r, g, b] = c.map((v) => v / 255).map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4))
      return 0.2126 * r + 0.7152 * g + 0.0722 * b
    }
    const found = new Set<string>()
    for (const el of document.querySelectorAll('body *')) {
      const text = [...el.childNodes].filter((n) => n.nodeType === 3 && n.textContent!.trim()).map((n) => n.textContent!.trim())[0]
      if (
        !text ||
        !el.checkVisibility({ opacityProperty: true, visibilityProperty: true }) ||
        el.closest(':disabled, [aria-hidden=true], svg')
      )
        continue
      const back = behind(el)
      if (!back) continue
      const style = getComputedStyle(el)
      const [a, b] = [light(over(rgba(style.color), back)), light(back)].sort((x, y) => y - x)
      const ratio = (a + 0.05) / (b + 0.05)
      const large = parseFloat(style.fontSize) >= 24
      if (ratio < (large ? 3 : 4.5)) found.add(`"${text.slice(0, 30)}" is too faint (${ratio.toFixed(1)})`)
    }
    for (const b of document.querySelectorAll('button, a'))
      if (!b.textContent!.trim() && !b.getAttribute('aria-label') && !b.querySelector('img[alt]'))
        found.add(`a button with no name: ${b.className.slice(0, 40)}`)
    return [...found]
  })

for (const [name, [width, height]] of Object.entries(sizes))
  test(`${name}: nothing runs off the side, all text is readable, and the browser reports no errors`, async ({ page }) => {
    test.setTimeout(240_000)
    const faults: string[] = []
    page.on('pageerror', (e) => faults.push(`${page.url()}: ${e.message}`))
    page.on('console', (m) => m.type() === 'error' && faults.push(`${page.url()}: ${m.text()}`))
    await signIn(page, 'Farah')
    await page.setViewportSize({ width, height })
    for (const path of await pages(page)) {
      await page.goto(path)
      await page.waitForLoadState('load')
      await page.waitForTimeout(900)
      const wide = await page.evaluate(() => {
        const over = document.documentElement.scrollWidth - innerWidth
        if (over <= 1) return null
        const worst = [...document.querySelectorAll('main *')].sort(
          (a, b) => b.getBoundingClientRect().right - a.getBoundingClientRect().right,
        )[0]
        return `${over}px too wide, because of ${worst.tagName} "${worst.textContent?.slice(0, 40)}"`
      })
      if (wide) faults.push(`${path}: ${wide}`)
      faults.push(...(await unreadable(page)).map((x) => `${path}: ${x}`))
    }
    expect(faults).toEqual([])
  })
