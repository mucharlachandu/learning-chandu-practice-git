import { defineConfig, devices } from '@playwright/test'

/**
 * End-to-end tests drive the real SPA (Vite) against the real API and PostgreSQL.
 * Locally both servers are started automatically (or reused if already running);
 * in CI the API is started by the workflow with a Testcontainers-free service database.
 */
export default defineConfig({
  testDir: './e2e',
  timeout: 60_000,
  fullyParallel: true,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['github'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: 'http://localhost:5173',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
  webServer: [
    {
      command: 'dotnet run --project ../src/DigitalBank.Api --launch-profile http',
      url: 'http://localhost:5018/health/ready',
      reuseExistingServer: !process.env.CI,
      timeout: 180_000,
    },
    {
      command: 'npm run dev',
      url: 'http://localhost:5173',
      reuseExistingServer: !process.env.CI,
    },
  ],
})
