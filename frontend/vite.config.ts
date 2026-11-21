import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The backend (backend/pixelpipe/api.py) runs on 127.0.0.1:8000; proxy /api to it.
// PIXELPIPE_API overrides the target (the Playwright e2e backend runs on 8010).
// The e2e instance (PIXELPIPE_API set) gets its own dep cache: two Vite servers sharing node_modules/.vite fight over it.
export default defineConfig({
  cacheDir: process.env.PIXELPIPE_API ? 'node_modules/.vite-e2e' : 'node_modules/.vite',
  plugins: [react(), tailwindcss()],
  resolve: { alias: { '@': path.resolve(import.meta.dirname, './src') } },
  server: {
    port: 5173,
    proxy: { '/api': process.env.PIXELPIPE_API ?? 'http://127.0.0.1:8000' },
  },
})
