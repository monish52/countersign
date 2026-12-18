import { expect, type Page, test } from '@playwright/test'
import { openGuide, signAndSend, signIn, slide, startTest } from './helpers'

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
  const guide = await openGuide(page)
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

test('the guide never covers the button it asks for', async ({ page }) => {
  await signIn(page, 'Farah')
  const guide = await openGuide(page)
  const free = async (name: string) => {
    const button = page.getByRole('button', { name, exact: true }).first()
    await expect(button).toBeVisible()
    await page.waitForTimeout(800)
    const [a, b] = [(await button.boundingBox())!, (await guide.boundingBox())!]
    expect(a.x + a.width <= b.x || b.x + b.width <= a.x || a.y + a.height <= b.y || b.y + b.height <= a.y, name).toBe(true)
  }
  await guide.getByRole('button', { name: 'Go to step 5' }).click()
  await free("It's a real problem")
  await guide.getByRole('button', { name: 'Go to step 4' }).click()
  await page.getByRole('button', { name: 'Continue as Meera N' }).click()
  await free('Take the photo')
})

test('a new tour asks before it puts a used lab back, and nobody else is signed out', async ({ page, browser }) => {
  await signIn(page, 'Meera')
  const mine = await startTest(page, 'Water content') // somebody has worked in the lab
  const other = await (await browser.newContext()).newPage() // a second visitor, half-way through something
  await signIn(other, 'Kavya')
  await signIn(page, 'Farah') // a new visit
  const status = (id: string) =>
    page.evaluate(async (id) => {
      const token = { authorization: `Bearer ${sessionStorage.getItem('token')}` }
      return {
        fresh: (await (await fetch('/api/people')).json()).fresh,
        mine: (await fetch(`/api/samples/${id}`, { headers: token })).status,
      }
    }, id)

  // "Use it as it is" leaves the lab alone, and the tour starts.
  const guide = await openGuide(page, false)
  expect(await status(mine)).toEqual({ fresh: false, mine: 200 })

  // A new tour asks again, and "Put it back" starts the lab again.
  await guide.getByRole('button', { name: 'Go to step 6' }).click()
  await guide.getByRole('button', { name: 'Finish' }).click()
  await page.getByRole('button', { name: 'Guided demo' }).click()
  await expect(guide.getByRole('heading', { name: 'Start in a fresh practice lab?' })).toBeVisible()
  await guide.getByRole('button', { name: 'Put it back' }).click()
  await expect(guide.getByRole('heading', { name: 'Getting the practice lab ready' })).toBeVisible()
  await expect(guide.getByRole('heading', { name: 'A month in the lab' })).toBeVisible({ timeout: 80_000 })
  expect(await status(mine)).toEqual({ fresh: true, mine: 404 }) // her test went with the old lab
  await expect(page.getByRole('button', { name: /Farah A/ })).toBeVisible() // still the person who signed in
  for (const step of [2, 3, 4]) {
    await guide.getByRole('button', { name: `Go to step ${step}` }).click()
    await expect(guide.getByRole('button', { name: 'Show me' })).toBeEnabled() // each step has its test again
  }

  // The second visitor was not signed out by it.
  await other.reload()
  await expect(other.getByRole('link', { name: 'Bench', exact: true })).toBeVisible()
  await expect(other.getByRole('button', { name: /Kavya R/ })).toBeVisible()
  await other.context().close()

  // Hiding the guide and opening it again is the same tour, so nothing is asked.
  await page.getByRole('button', { name: 'Hide the guide' }).click()
  await page.getByRole('button', { name: 'Guided demo' }).click()
  await expect(guide.getByRole('heading', { name: 'Do a test yourself' })).toBeVisible()
  await page.waitForTimeout(1500)
  await expect(guide.getByRole('heading', { name: 'Do a test yourself' })).toBeVisible()
})

test('the dashboard agrees with the list of tests', async ({ page }) => {
  await signIn(page, 'Farah')
  const token = await page.evaluate(() => sessionStorage.getItem('token'))
  const get = async (path: string) => (await page.request.get(`/api${path}`, { headers: { authorization: `Bearer ${token}` } })).json()
  const samples = (await get('/samples')) as { status: string }[]
  await page.goto('/')
  const section = page.locator('section', { has: page.getByRole('heading', { name: 'Where every test is' }) })
  const shown = async () => (await section.getByRole('link').allInnerTexts()).reduce((sum, t) => sum + Number(t.match(/\d+/)?.[0] ?? 0), 0)
  await expect.poll(shown).toBe(samples.length)
})

/** Signs in as the analyst, dips the probe once for each number, and leaves the page open. */
async function acidity(page: Page, ...values: number[]) {
  const id = await startTest(page, 'Acidity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  for (const [i, v] of values.entries()) {
    if (i > 0) await page.getByRole('listitem').getByRole('button', { name: 'Dip the probe' }).click() // back to a step already done
    await slide(page, 'How acidic the syrup is', v)
    await page.getByRole('button', { name: 'Dip the probe', exact: true }).last().click() // the first is the step in the list
    await expect(page.locator('[data-result]')).toHaveText(v.toFixed(2))
  }
  return id
}

test('a left-out reading reaches the officer, who sees it, confirms it and signs', async ({ page }) => {
  await signIn(page, 'Meera')
  const id = await acidity(page, 5.31, 5.02)
  await signAndSend(page)
  await signIn(page, 'Farah')
  await page.goto(`/samples/${id}`)
  await expect(page.getByText('No reason given')).toBeVisible()
  await expect(page.getByText('Used', { exact: true })).toBeVisible()
  await page.getByRole('link', { name: 'Decide' }).click()
  await page.getByRole('button', { name: "It's a real problem" }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('textbox').first().fill('Asked the analyst. The probe was not rinsed.')
  await dialog.getByLabel('Your PIN').fill('1234')
  await dialog.getByRole('button').last().click()
  await expect(dialog).toBeHidden()
  await page.goto(`/samples/${id}`)
  await page.getByRole('button', { name: 'Approve and sign' }).click()
  await dialog.getByRole('textbox').first().fill('The second reading is right.')
  await dialog.getByLabel('Your PIN').fill('1234')
  await dialog.getByRole('button', { name: 'Sign approval' }).click()
  await expect(page.getByText(/approved this/)).toBeVisible()
})

test('a display reading somebody turns down stays in the record', async ({ page }) => {
  await signIn(page, 'Meera')
  const id = await startTest(page, 'Water purity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await slide(page, 'What the meter shows', 1.85)
  await page.getByRole('button', { name: 'Photograph it' }).click()
  await page.getByRole('button', { name: 'No, the camera misread it' }).click()
  await expect(page.getByText('Not used: The camera misread it')).toBeVisible()
  await slide(page, 'What the meter shows', 0.9)
  await page.getByRole('button', { name: 'Photograph it' }).click()
  await page.getByRole('button', { name: 'Yes', exact: true }).click()
  await signAndSend(page)
  await signIn(page, 'Farah')
  await page.goto(`/samples/${id}`)
  await expect(page.getByText('1.85 uS/cm', { exact: true })).toBeVisible()
  await expect(page.getByText('The reading that was left out would have failed', { exact: true })).toBeVisible()
})

test('a reading that arrives after signing does not replace the signed number', async ({ page }) => {
  await signIn(page, 'Meera')
  const id = await startTest(page, 'Acidity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await expect(page.getByRole('heading', { name: 'Dip the probe' })).toBeVisible()
  await page.getByRole('button', { name: 'Pull the network cable' }).click()
  await page.getByRole('button', { name: 'Dip the probe', exact: true }).click()
  await page.waitForTimeout(2500)
  await page.getByRole('button', { name: 'Type the number instead' }).click()
  await page.getByLabel('What does it say, in pH?').fill('4.80')
  await page.getByRole('button', { name: 'Use this number' }).click()
  await signAndSend(page)
  await page.getByRole('button', { name: 'Plug it back in' }).click()
  await page.goto(`/samples/${id}`)
  await expect(page.getByText('Came after signing')).toBeVisible()
  await expect(page.getByText('4.80').first()).toBeVisible()
  await expect(page.getByText('This number was typed by hand', { exact: true })).toBeVisible()
})

test('two people at two screens: the box says whose turn it is', async ({ page, browser }) => {
  await signIn(page, 'Meera')
  await startTest(page, 'Acidity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await expect(page.getByRole('heading', { name: 'Dip the probe' })).toBeVisible()
  await page.waitForTimeout(1500)
  const other = await browser.newPage()
  await signIn(other, 'Joseph')
  await startTest(other, 'Acidity') // opening a page takes nothing away from Meera
  await expect(other.getByText('Another test has the bench')).toBeVisible()
  await expect(page.getByText('Another test has the bench')).toBeHidden()
  await other.getByRole('button', { name: 'Use the bench for this test' }).click()
  await expect(page.getByText('Another test has the bench')).toBeVisible()
  await page.getByRole('button', { name: 'Use the bench for this test' }).click()
  await expect(page.getByText('Another test has the bench')).toBeHidden()
  await page.getByRole('button', { name: 'Dip the probe', exact: true }).last().click()
  await expect(page.locator('[data-result]')).toBeVisible()
  await other.close()
})

test('a tab that is simply closed does not keep the bench', async ({ page, browser }) => {
  const gone = await browser.newPage()
  await signIn(gone, 'Joseph')
  await startTest(gone, 'Acidity')
  await gone.waitForTimeout(1000)
  await gone.close()
  await page.waitForTimeout(4000)
  await signIn(page, 'Meera')
  await startTest(page, 'Acidity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await page.getByRole('button', { name: 'Dip the probe', exact: true }).last().click()
  await expect(page.locator('[data-result]')).toBeVisible()
})

test('a trial run under a made-up name is on the dashboard', async ({ page }) => {
  await signIn(page, 'Farah')
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Readings that belong to no test' })).toBeVisible()
  await expect(page.getByText('It was called TRIAL-1')).toBeVisible()
})

test('somebody else can open a test but not add to it', async ({ page }) => {
  await signIn(page, 'Meera')
  const id = await startTest(page, 'Acidity')
  await signIn(page, 'Joseph')
  await page.goto(`/bench/${id}`)
  await expect(page.getByRole('button', { name: 'Scan the label' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Continue as Meera N' }).click()
  await expect(page.getByRole('button', { name: 'Scan the label' })).toBeVisible()
})

test('a changed record is found when the signatures are checked', async ({ page }) => {
  test.skip(!!process.env.E2E_URL?.startsWith('https'), 'this one leaves a broken record behind, so it never runs on the live site')
  await signIn(page, 'Farah')
  await page.goto('/boxes')
  const card = page.locator('section', { has: page.getByRole('heading', { name: 'Bench 1' }) })
  await card.getByRole('button', { name: 'Tamper' }).first().click()
  await page.getByLabel('Make it say').fill('1.2345')
  await page.getByRole('button', { name: 'Change it' }).click()
  await card.getByRole('button', { name: 'Check every signature' }).click()
  await expect(card.getByRole('status')).toHaveAttribute('data-good', 'false')
  // While the log is broken no test can be approved, so the lab is put back for whoever comes next.
  await expect(async () => {
    const token = await page.evaluate(() => sessionStorage.getItem('token'))
    const reset = await page.request.post('/api/practice/reset', { headers: { authorization: `Bearer ${token}` } })
    expect(reset.ok()).toBe(true)
  }).toPass()
})
