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
  },
  projects: [
    {
      name: 'phone',
      use: {
        ...devices['Pixel 7'],
        launchOptions: { executablePath: process.env['CHROMIUM_PATH'] },
      },
    },
    // The other engines run only the patient tests. The rest checks the server, not the browser.
    {
      name: 'iphone',
      testMatch: /(patient-intake|react)\.spec\.ts/,
      use: { ...devices['iPhone 15'] },
    },
    {
      name: 'firefox',
      testMatch: /(patient-intake|react)\.spec\.ts/,
      use: { ...devices['Desktop Firefox'], viewport: { width: 412, height: 839 } },
    },
  ],
});
