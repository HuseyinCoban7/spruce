import react from '@vitejs/plugin-react'
import type { Plugin } from 'vite'
import { defineConfig } from 'vitest/config'

// index.html's Content-Security-Policy (spec §2.5 F6) governs the built app. The dev server's React Fast Refresh needs an
// inline script, so `vite` (serve only, never the build) leaves the meta out.
const devServerWithoutCsp: Plugin = {
  name: 'dev-server-without-csp',
  apply: 'serve',
  transformIndexHtml: {
    order: 'pre',
    handler: (html) => html.replace(/<meta\s+http-equiv="Content-Security-Policy"[^>]*>\s*/, ''),
  },
}

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), devServerWithoutCsp],
  base: './',
  build: {
    outDir: '../src/PcCleaner.App/wwwroot',
    emptyOutDir: true,
  },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/setupTests.ts'],
    passWithNoTests: true,
  },
})
