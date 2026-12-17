import { expect, type Page } from '@playwright/test'

export async function signIn(page: Page, name: string) {
  await page.goto('/sign-in')
  await page.evaluate(() => sessionStorage.clear())
  await page.goto('/sign-in')
  await page.getByRole('radio', { name: new RegExp(name) }).check({ force: true })
  await page.getByLabel('PIN').fill('1234')
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByRole('link', { name: 'Bench', exact: true })).toBeVisible()
}

/** Starts a test from the bench, the way an analyst would. */
export async function startTest(page: Page, test: string) {
  await page.goto('/bench')
  await page.getByRole('button', { name: 'Start a new test' }).click()
  await page.getByRole('combobox').selectOption({ label: test })
  await page.getByRole('button', { name: 'Start the test' }).click()
  await page.waitForURL(/\/bench\/S-/)
  await expect(page.getByRole('heading', { level: 1, name: new RegExp(test) })).toBeVisible()
  return page.url().split('/').pop()!
}

export async function slide(page: Page, label: string, value: number) {
  await page.getByLabel(label).evaluate((el, v) => {
    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!.call(el, String(v))
    el.dispatchEvent(new Event('input', { bubbles: true }))
  }, value)
}

export async function signAndSend(page: Page) {
  await page.getByLabel('Your PIN').fill('1234')
  await page.getByRole('button', { name: 'Sign and send' }).click()
  await expect(page.getByRole('heading', { name: 'Sent to the quality officer' })).toBeVisible()
}
