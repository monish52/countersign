import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5173,
    proxy: { '/api': 'http://localhost:5200', '/live': { target: 'http://localhost:5200', ws: true } },
  },
  // The server hands out the built pages, so a demo needs only one address.
  build: { outDir: '../src/Countersign.Server/wwwroot', emptyOutDir: true, chunkSizeWarningLimit: 900 },
  // The e2e folder belongs to Playwright, which drives a real browser.
  test: { include: ['src/**/*.test.ts'] },
})
