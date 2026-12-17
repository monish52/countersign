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

for (const [name, [width, height]] of Object.entries(sizes))
  test(`${name}: nothing runs off the side, and the browser reports no errors`, async ({ page }) => {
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
    }
    expect(faults).toEqual([])
  })
