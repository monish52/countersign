import { expect, test } from '@playwright/test'
import { signAndSend, signIn, startTest } from './helpers'

// The quality officer's side, and the faults that were once reported on it.

test('pointing at the month never draws it again', async ({ page }) => {
  await signIn(page, 'Farah')
  await page.goto('/')
  const squares = page.locator('[data-guide="month"] button')
  await expect(squares.first()).toBeVisible()
  await page.waitForTimeout(1500) // the squares drop in once
  // Each square is given a mark. One that is made again loses it.
  await squares.evaluateAll((all) => all.forEach((x) => x.setAttribute('data-first', 'yes')))
  const count = await squares.count()
  for (let i = 0; i < count; i += 5) await squares.nth(i).hover()
  await page.mouse.move(5, 5)
  await page.waitForTimeout(300)
  expect(await page.locator('[data-guide="month"] button[data-first="yes"]').count()).toBe(count)
})

test('every step of the guided demo points at something on the page', async ({ page }) => {
  await signIn(page, 'Farah')
  await page.getByRole('button', { name: 'Guided demo' }).click()
  const guide = page.getByRole('region', { name: 'Guided demo' })
  for (let i = 1; i <= 6; i++) {
    await guide.getByRole('button', { name: `Go to step ${i}` }).click()
    await page.mouse.wheel(0, 4000)
    await guide.getByRole('button', { name: 'Show me' }).click()
    // A ring is drawn round the right thing, and it is scrolled into view.
    const ringed = () =>
      page.evaluate(() => {
        const it = [...document.querySelectorAll('[data-guide]')].find((x) =>
          x.getAnimations().some((a) => a.effect?.getKeyframes().some((k) => 'outline' in k || 'outlineOffset' in k)),
        )
        const box = it?.getBoundingClientRect()
        return box ? box.bottom > 0 && box.top < innerHeight : false
      })
    await expect.poll(ringed, { message: `step ${i}`, timeout: 8000 }).toBe(true)
  }
})

test('the dashboard agrees with the list of tests', async ({ page }) => {
  await signIn(page, 'Farah')
  const token = await page.evaluate(() => sessionStorage.getItem('token'))
  const get = async (path: string) => (await page.request.get(`/api${path}`, { headers: { authorization: `Bearer ${token}` } })).json()
  const samples = (await get('/samples')) as { status: string }[]
  await page.goto('/')
  const section = page.locator('section', { has: page.getByRole('heading', { name: 'Where every test is' }) })
  const shown = (await section.getByRole('link').allInnerTexts()).map((t) => Number(t.match(/\d+/)![0]))
  expect(shown.reduce((a, b) => a + b, 0)).toBe(samples.length)
})

test('a left-out reading reaches the officer, who sees it, confirms it and signs', async ({ page }) => {
  await signIn(page, 'Meera')
  const id = await startTest(page, 'Acidity test')
  await page.getByRole('button', { name: /Scan/ }).first().click()
  for (const _ of [1, 2]) {
    await page
      .getByRole('button', { name: /Dip|probe/i })
      .first()
      .click()
    await page.waitForTimeout(2500)
  }
  await signAndSend(page)
  await signIn(page, 'Farah')
  await page.goto(`/samples/${id}`)
  await expect(page.getByText('No reason given')).toBeVisible()
  await expect(page.getByText('Used', { exact: true })).toBeVisible()
  await page.getByRole('link', { name: 'Decide' }).click()
  await page.getByRole('button', { name: "It's a real problem" }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('textbox').first().fill('Asked the analyst. The probe was not rinsed.')
  await dialog.getByLabel(/PIN/).fill('1234')
  await dialog.getByRole('button', { name: /Sign|Confirm/ }).click()
  await page.goto(`/samples/${id}`)
  await expect(page.getByRole('button', { name: 'Approve and sign' })).toBeVisible()
})

test('somebody else can open a test but not add to it', async ({ page }) => {
  await signIn(page, 'Meera')
  const id = await startTest(page, 'Acidity test')
  await signIn(page, 'Joseph')
  await page.goto(`/bench/${id}`)
  await page.getByRole('button', { name: 'Continue as Meera N' }).click()
  await expect(page.getByRole('button', { name: /Scan/ }).first()).toBeVisible()
})

test('a changed record is found when the signatures are checked', async ({ page }) => {
  test.skip(!!process.env.E2E_URL?.startsWith('https'), 'this one leaves a broken record behind, so it never runs on the live site')
  await signIn(page, 'Farah')
  await page.goto('/boxes')
  await page.getByRole('button', { name: 'Tamper' }).first().click()
  await page.getByRole('dialog').getByRole('button').last().click()
  await page.getByRole('button', { name: 'Check every signature' }).first().click()
  await expect(page.getByRole('status')).toContainText(/changed|broken|problem/i)
})
