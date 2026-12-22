import { defineConfig, devices } from '@playwright/test';

/** Runs against the full system: `docker compose up --build --wait` first. */
export default defineConfig({
  testDir: 'tests',
  forbidOnly: !!process.env['CI'],
  retries: 0,
  reporter: process.env['CI'] ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: process.env['BASE_URL'] ?? 'http://localhost:8080',
    trace: 'retain-on-failure',
    launchOptions: { executablePath: process.env['CHROMIUM_PATH'] },
  },
  projects: [{ name: 'phone', use: { ...devices['Pixel 7'] } }],
});
