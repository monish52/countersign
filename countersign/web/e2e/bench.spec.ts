import { expect, test } from '@playwright/test'
import { signAndSend, signIn, slide, startTest } from './helpers'

// Every test is done from start to finish with nothing typed except the PIN.

test.beforeEach(async ({ page }) => signIn(page, 'Meera'))

test('water content: the scale records each weight by itself', async ({ page }) => {
  await startTest(page, 'Water content')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  for (const step of ['Weigh before drying', 'Weigh after drying']) {
    await expect(page.getByRole('heading', { name: step })).toBeVisible()
    await page.getByRole('button', { name: 'Put it on the scale' }).click()
    await expect(page.getByText('STEADY, RECORDED')).toBeVisible()
  }
  await expect(page.getByRole('heading', { name: 'Check the result and sign' })).toBeVisible()
  await signAndSend(page)
})

test('acidity: the meter sends its reading when it settles', async ({ page }) => {
  await startTest(page, 'Acidity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await slide(page, 'How acidic the syrup is', 5.02)
  await page.getByRole('button', { name: 'Dip the probe', exact: true }).click()
  await expect(page.locator('[data-result]')).toHaveText('5.02')
  await expect(page.getByText('Within the limit')).toBeVisible()
  await signAndSend(page)
})

test('leak test: a failed test is kept after the next file replaces it', async ({ page }) => {
  await startTest(page, 'Glove leak test')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await slide(page, 'Size of the hole', 92)
  await page.getByRole('button', { name: 'Run the test' }).click()
  await expect(page.getByText('Outside the limit')).toBeVisible()
  await page.getByRole('button', { name: /Run the leak tester/ }).click()
  await slide(page, 'Size of the hole', 12)
  await page.getByRole('button', { name: 'Run the test' }).click()
  await expect(page.locator('[data-result]')).toHaveText('12.0')
  await expect(page.getByText('One reading was left out, and you gave no reason.')).toBeVisible()
  await signAndSend(page)
  await expect(page.getByText('There is something to decide first.')).toBeVisible()
})

test('water purity: the camera reads the display and a person confirms it', async ({ page }) => {
  await startTest(page, 'Water purity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await slide(page, 'What the meter shows', 0.97)
  await page.getByRole('button', { name: 'Photograph it' }).click()
  await expect(page.getByText('It reads 0.97. Is that right?')).toBeVisible()
  await page.getByRole('button', { name: 'Yes, record it' }).click()
  await expect(page.locator('[data-result]')).toHaveText('0.97')
  await signAndSend(page)
})

test('strength: both weights and the results file', async ({ page }) => {
  await startTest(page, 'Strength test')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  for (let i = 0; i < 2; i++) {
    await page.getByRole('button', { name: 'Put it on the scale' }).click()
    await expect(page.getByText('STEADY, RECORDED')).toBeVisible()
    await page.waitForTimeout(1600)
  }
  await slide(page, 'Medicine in the tablet', 99.6)
  await page.getByRole('button', { name: 'Start the run' }).click()
  await expect(page.locator('[data-result]')).toHaveText('99.6')
  await signAndSend(page)
})

test('room air: a photo taken too soon is allowed, and marked', async ({ page }) => {
  await startTest(page, 'Room air check')
  await page.getByRole('button', { name: 'Print the label', exact: true }).click()
  await expect(page.getByText('Code on the door')).toBeVisible()
  await page.getByRole('button', { name: 'Scan both codes' }).click()
  await page.getByRole('button', { name: 'Start the sampler' }).click()
  await expect(page.getByText('Code on the incubator')).toBeVisible()
  await page.getByRole('button', { name: 'Scan both codes' }).click()
  await expect(page.getByText('This plate needs 48 hours of warmth.')).toBeVisible()
  await slide(page, 'Spots on the plate', 3)
  await page.getByRole('button', { name: 'Take the photo' }).click()
  await expect(page.locator('[data-result]')).toHaveText('3')
  await signAndSend(page)
  await expect(page.getByText('There is something to decide first.')).toBeVisible()
})

test('a reading can be left out with a reason, and used again', async ({ page }) => {
  await startTest(page, 'Acidity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await page.getByRole('button', { name: 'Dip the probe', exact: true }).click()
  await expect(page.locator('[data-result]')).toBeVisible()
  await page.getByRole('button', { name: "Don't use this reading" }).click()
  await page.getByRole('button', { name: 'Spilled' }).click()
  await page.getByRole('dialog').getByRole('button', { name: "Don't use this reading" }).click()
  await expect(page.getByText('Not used: Spilled')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Dip the probe', exact: true })).toBeVisible() // the step is open again
  await page.getByRole('button', { name: 'Use it again' }).click()
  await expect(page.locator('[data-result]')).toBeVisible()
})

test('a number can be typed, and says so', async ({ page }) => {
  await startTest(page, 'Acidity')
  await page.getByRole('button', { name: 'Scan the label' }).click()
  await page.getByRole('button', { name: 'Type the number instead' }).click()
  await page.getByLabel('What does it say, in pH?').fill('5.10')
  await page.getByRole('button', { name: 'Use this number' }).click()
  await expect(page.getByText('Typed by hand. The officer will see that.')).toBeVisible()
  await expect(page.getByText('One number was typed by hand.')).toBeVisible()
})
