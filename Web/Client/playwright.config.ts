// End-to-end tests for the critical flows (factory/tasks.md, Phase 3):
//   register / log in → connect a database → build a report → schedule it.
//
// Prerequisites:
//   - the seeded PostgreSQL from docker-compose: `docker compose up -d postgres`
//     (override with E2E_PG_HOST / E2E_PG_PORT / E2E_PG_USER / E2E_PG_PASSWORD / E2E_PG_DATABASE)
//   - a Chromium for Playwright: `npm run e2e:install`
// Playwright starts the ASP.NET Core backend (fresh temporary SQLite database, advanced
// builder enabled) and the Vite dev server, then runs the specs in ./e2e.
import { defineConfig, devices } from '@playwright/test';
import { mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const backendPort = Number(process.env.E2E_BACKEND_PORT ?? 54190);
const webPort = Number(process.env.E2E_WEB_PORT ?? 5190);
const dataDir = process.env.E2E_DATA_DIR ?? mkdtempSync(join(tmpdir(), 'querytree-e2e-'));

export default defineConfig({
  testDir: './e2e',
  timeout: 90_000,
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: 1,
  retries: process.env.CI ? 1 : 0,
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: `http://localhost:${webPort}`,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    viewport: { width: 1440, height: 900 },
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } }],
  webServer: [
    {
      command: 'dotnet run --no-launch-profile --project ..',
      url: `http://localhost:${backendPort}/api/v1/settings`,
      timeout: 180_000,
      reuseExistingServer: false,
      env: {
        ASPNETCORE_URLS: `http://localhost:${backendPort}`,
        ASPNETCORE_ENVIRONMENT: 'Development',
        ConnectionStrings__DefaultConnection: `Filename=${join(dataDir, 'querytree.db')};`,
        Passwords__Keyfile: join(dataDir, 'querytree.key'),
        Customization__AllowAdvancedQuery: 'true',
        // Emails are attempted against a non-listening port: the flows must not depend on mail.
        Email__SmtpHost: process.env.E2E_SMTP_HOST ?? 'localhost',
        Email__SmtpPort: process.env.E2E_SMTP_PORT ?? '1',
        Email__SenderAddress: 'querytree@localhost',
        Email__UseAuthentication: 'false',
        Logging__LogLevel__Default: 'Warning',
      },
    },
    {
      // --bypass-lock: allow running alongside a developer's own `npm run dev` (separate port + backend).
      command: `npx vite --port ${webPort} --strictPort --bypass-lock`,
      url: `http://localhost:${webPort}`,
      timeout: 60_000,
      reuseExistingServer: false,
      env: { QUERYTREE_BACKEND: `http://localhost:${backendPort}` },
    },
  ],
});
