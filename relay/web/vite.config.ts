import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    port: 5174,
    proxy: { '/api': 'http://localhost:5210', '/live': { target: 'http://localhost:5210', ws: true } },
  },
  // The server hands out the built pages, so a demo needs only one address.
  build: { outDir: '../src/Relay/wwwroot', emptyOutDir: true, chunkSizeWarningLimit: 900 },
})
