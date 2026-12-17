import { expect, type Page, test } from '@playwright/test'
import { signIn } from './helpers'

// When somebody else does something, every open page asks the server again. Nothing on it may be drawn again.

/** An analyst starts a test on another screen, which the server tells every open page about. */
async function somebodyElse(page: Page) {
  const { token } = await (await page.request.post('/api/sign-in', { data: { userId: 'joseph', pin: '1234' } })).json()
  const answer = await page.request.post('/api/samples', {
    headers: { authorization: `Bearer ${token}` },
    data: { product: 'Cough syrup 100 ml', batch: 'LIVE-1', methodId: 'acidity' },
  })
  expect(answer.ok()).toBe(true)
}

for (const path of ['/', '/samples', '/boxes'])
  test(`${path}: live news draws nothing again, and the page stays where it was`, async ({ page }) => {
    await signIn(page, 'Farah')
    await page.goto(path)
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await page.waitForTimeout(2500) // what drops in once has dropped in
    await page.evaluate(() => scrollTo(0, 200))
    const place = await page.evaluate(() => scrollY)
    // Each element is given a mark. One that is made again loses it.
    const marked = await page.evaluate(() => {
      // This list holds the newest lines, so the oldest leaves when a new one comes. That is news, and not drawing again.
      const all = [...document.querySelectorAll('aside *, main, main *')].filter((el) => !el.closest('[data-rolls]'))
      all.forEach((el) => el.setAttribute('data-first', 'yes'))
      return all.length
    })
    const asked = page.waitForResponse((r) => r.url().endsWith('/api/overview')) // the menu's own number asks on every page
    await somebodyElse(page)
    await asked
    await page.waitForTimeout(1500)
    expect(await page.locator('[data-first]').count()).toBe(marked)
    expect(await page.evaluate(() => scrollY)).toBe(place)
  })

test('a page seen before comes back at once, with no spinner, at the place it was left', async ({ page }) => {
  await signIn(page, 'Farah')
  await page.getByRole('link', { name: 'Tests', exact: true }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Tests' })).toBeVisible()
  await page.evaluate(() => scrollTo(0, 300))
  await page.getByRole('link', { name: 'Overview', exact: true }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'What the machines said' })).toBeVisible()
  expect(await page.evaluate(() => scrollY)).toBe(0)
  await page.evaluate(() => {
    const w = window as unknown as { blank: string[] }
    w.blank = []
    const look = () => {
      const main = document.querySelector('main')
      if (!main) w.blank.push('no page')
      else if (getComputedStyle(main).opacity !== '1') w.blank.push('faded')
      requestAnimationFrame(look)
    }
    look()
  })
  await page.goBack()
  await expect(page.getByRole('heading', { level: 1, name: 'Tests' })).toBeVisible()
  await page.waitForTimeout(500)
  expect(await page.evaluate(() => (window as unknown as { blank: string[] }).blank)).toEqual([])
  expect(await page.evaluate(() => scrollY)).toBe(300)
})
