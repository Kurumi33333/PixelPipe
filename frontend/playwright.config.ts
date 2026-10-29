import { defineConfig, devices } from '@playwright/test'

// Isolated stack: e2e backend (temp projects dir) on 8010 + Vite on 5174 proxying to it.
export default defineConfig({
  testDir: './e2e',
  timeout: 90_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: 1,
  reporter: [['list']],
  use: { baseURL: 'http://127.0.0.1:5174', viewport: { width: 1440, height: 960 }, trace: 'retain-on-failure' },
  projects: [{
    name: 'chromium',
    use: {
      ...devices['Desktop Chrome'],
      viewport: { width: 1440, height: 960 },
      // sandboxed/CI machines with a preinstalled Chromium: PW_CHROMIUM=/path/to/chromium
      ...(process.env.PW_CHROMIUM ? { launchOptions: { executablePath: process.env.PW_CHROMIUM } } : {}),
    },
  }],
  webServer: [
    {
      command: 'uv run --directory ../backend python scripts/e2e_server.py --port 8010',
      url: 'http://127.0.0.1:8010/api/status',
      reuseExistingServer: false,
      timeout: 60_000,
    },
    {
      command: 'npx vite --port 5174 --strictPort --host 127.0.0.1',
      url: 'http://127.0.0.1:5174',
      env: { PIXELPIPE_API: 'http://127.0.0.1:8010' },
      reuseExistingServer: false,
      timeout: 60_000,
    },
  ],
})
