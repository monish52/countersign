import { defineConfig } from '@playwright/test'

// Uses the app the way a person would. Start it first, then: npm run e2e
// Set E2E_URL to test another address, such as the live site.
export default defineConfig({
  testDir: 'e2e',
  timeout: 90_000,
  expect: { timeout: 12_000 },
  workers: 1, // everybody shares one bench box
  use: {
    baseURL: process.env.E2E_URL ?? 'http://localhost:5200',
    viewport: { width: 1360, height: 860 },
    screenshot: 'only-on-failure',
    channel: process.env.CI ? undefined : 'msedge',
  },
  reporter: [['list']],
})
