// Critical flows (from the Phase 3 plan):
//   register → connect a database → build a report (wizard + visual builder) → schedule it.
// Runs against the seeded sample schema in docker/seed/postgres (customers / orders / …).
import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';

const pg = {
  host: process.env.E2E_PG_HOST ?? 'localhost',
  port: process.env.E2E_PG_PORT ?? '5432',
  user: process.env.E2E_PG_USER ?? 'querytree',
  password: process.env.E2E_PG_PASSWORD ?? 'querytree',
  database: process.env.E2E_PG_DATABASE ?? 'querytree',
};

const run = Date.now().toString(36);
const user = { first: 'Erin', last: 'Tester', org: 'E2E Trading', email: `erin.${run}@example.test`, password: 'E2e!Passw0rd' };

test.describe.configure({ mode: 'serial' });

let connectionUrl = '';

async function signIn(page: Page) {
  await page.goto('/login');
  await page.getByLabel('Work email').fill(user.email);
  await page.getByLabel('Password').fill(user.password);
  await page.getByRole('button', { name: 'Log in' }).click();
  await expect(page.getByRole('heading', { name: 'My databases' })).toBeVisible();
}

test('signed-out visitors are sent to log in, keeping where they were going', async ({ page }) => {
  await page.goto('/databases/42');
  await expect(page).toHaveURL(/\/login\?returnUrl=%2Fdatabases%2F42/);
  await expect(page.getByRole('heading', { name: 'Log in' })).toBeVisible();
});

test('register a new organisation', async ({ page }) => {
  await page.goto('/register');
  await page.getByLabel('First name').fill(user.first);
  await page.getByLabel('Last name').fill(user.last);
  await page.getByLabel('Organisation').fill(user.org);
  await page.getByLabel('Work email').fill(user.email);
  await page.getByRole('textbox', { name: 'Password', exact: true }).fill(user.password);
  await page.getByLabel('Confirm password').fill(user.password);
  await page.getByRole('button', { name: 'Create account' }).click();

  await expect(page.getByRole('heading', { name: 'Connect your first database' })).toBeVisible();
  await expect(page.getByRole('complementary', { name: 'Primary' })).toContainText(user.org);
});

test('connect the sample PostgreSQL database', async ({ page }) => {
  await signIn(page);
  await page.getByRole('link', { name: 'Connect a database' }).first().click();

  await page.getByRole('radio', { name: /PostgreSQL/ }).click();
  await page.getByLabel('Connection name').fill('Sample Sales');
  await page.getByLabel('Server host').fill(pg.host);
  await page.getByLabel('Port').fill(pg.port);
  await page.getByLabel('Database name').fill(pg.database);
  await page.getByLabel('Username').fill(pg.user);

  // A wrong password is reported, not saved.
  await page.getByLabel('Password').fill('definitely-wrong');
  await page.getByRole('button', { name: 'Test connection' }).click();
  await expect(page.getByRole('alert')).toContainText("Couldn't connect");

  await page.getByLabel('Password').fill(pg.password);
  await page.getByRole('button', { name: 'Test connection' }).click();
  await expect(page.getByText('Connection successful')).toBeVisible();

  await page.getByRole('button', { name: 'Save connection' }).click();
  await expect(page.getByRole('heading', { name: 'Sample Sales' })).toBeVisible();
  await expect(page.getByText(/Connected · checked/)).toBeVisible();
  connectionUrl = new URL(page.url()).pathname;

  // The database model lists the seeded tables and their relationships.
  await page.getByRole('tab', { name: 'Database model' }).click();
  await page.getByRole('option', { name: 'orders' }).click();
  await expect(page.getByRole('button', { name: /customers · many : 1/ })).toBeVisible();
});

test('build a report with the guided wizard and schedule it', async ({ page }) => {
  await signIn(page);
  await page.goto(connectionUrl);
  await page.getByRole('link', { name: /Guided wizard/ }).click();

  // 1 · table + related table
  await page.getByRole('radio', { name: /^orders/ }).click();
  await page.getByRole('checkbox', { name: /^customers/ }).check();
  await expect(page.getByText('240 rows')).toBeVisible();
  await page.getByRole('button', { name: /Continue to columns/ }).click();

  // 2 · columns: add the customer's name
  await page.getByRole('checkbox', { name: /^name text/ }).check();
  await page.getByRole('button', { name: /Continue to filter/ }).click();

  // 3 · filter, summarise, sort
  await page.getByRole('button', { name: 'Add condition' }).click();
  await page.getByLabel('Filter 1 column').selectOption({ label: 'orders.status' });
  await page.getByLabel('Filter 1 operator').selectOption({ label: 'is not' });
  await page.getByLabel('Filter 1 value').fill('Cancelled');
  // A second condition: stored as a chain of engine Filter nodes, so this also checks the
  // chain ids are valid SQL aliases on a real database.
  await page.getByRole('button', { name: 'Add condition' }).click();
  await page.getByLabel('Filter 2 column').selectOption({ label: 'orders.total_amount' });
  await page.getByLabel('Filter 2 operator').selectOption({ label: 'is greater than / after' });
  await page.getByLabel('Filter 2 value').fill('0');
  await page.getByRole('button', { name: 'Add grouping' }).click();
  await page.getByLabel('Group 1 column').selectOption({ label: 'One row per customers.name' });
  await page.getByRole('button', { name: 'Add calculation' }).click(); // count
  await page.getByRole('button', { name: 'Add calculation' }).click(); // total of the first numeric column
  await page.getByLabel('Calculation 2 column').selectOption({ label: 'of orders.total_amount' });
  await page.getByRole('button', { name: 'Add sort' }).click();
  await page.getByLabel('Sort 1 column').selectOption({ label: 'Total total_amount (summarised)' });
  await page.getByLabel('Sort 1 direction').selectOption('desc');
  await expect(page.getByText('12 rows')).toBeVisible();

  // 4 · review + save
  await page.getByLabel('Report name').fill('Revenue by customer');
  await page.getByRole('button', { name: /Continue to review/ }).click();
  await expect(page.getByRole('cell', { name: 'Litware, Inc.' })).toBeVisible();
  await page.getByRole('button', { name: 'Save & view report' }).click();

  // Report page: live results, highest revenue first (matches the seed data).
  await expect(page.getByRole('heading', { name: 'Revenue by customer' })).toBeVisible();
  await expect(page.getByText('Last run successful · 12 rows')).toBeVisible();
  await expect(page.locator('.results-grid tbody tr').first()).toContainText('Litware, Inc.');
  await expect(page.locator('.results-grid tbody tr').first()).toContainText('5,528.50');

  // Schedule & email.
  await page.getByRole('button', { name: 'Schedule & email' }).click();
  const dialog = page.getByRole('dialog', { name: 'Schedule & email distribution' });
  await dialog.getByRole('radio', { name: 'Monthly' }).click();
  await dialog.getByLabel('Day of month').selectOption('1');
  await dialog.getByLabel('Time (24h, server time)').fill('06:00');
  await dialog.getByLabel(/Recipients/).fill('finance@example.test, not-an-email');
  await dialog.getByRole('button', { name: 'Save schedule' }).click();
  await expect(dialog.getByText('Not a valid email address: not-an-email')).toBeVisible();
  await dialog.getByRole('button', { name: 'Remove not-an-email' }).click();
  await dialog.getByRole('button', { name: 'Save schedule' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByText(/Scheduled · Monthly · 1st of the month · 06:00/)).toBeVisible();
});

test('build a chart report in the visual node builder', async ({ page }) => {
  await signIn(page);
  await page.goto(connectionUrl);
  await page.getByRole('link', { name: /Visual node builder/ }).click();

  await page.getByLabel('Start from table').selectOption('orders');
  // Pull in customers through the foreign key (adds a table + a pre-wired join).
  await page.getByRole('button', { name: /customers · many : 1/ }).click();
  await expect(page.locator('.react-flow__node')).toHaveCount(3);

  // Join is selected: clicking a palette item adds it after the selection.
  await page.getByRole('button', { name: 'Summarise', exact: true }).click();
  await page.getByRole('button', { name: 'Add grouping' }).click();
  await page.getByLabel('Group column 1', { exact: true }).selectOption({ label: 'name' });
  await page.getByLabel('Calculation 1', { exact: true }).selectOption({ label: 'Total (sum)' });
  await page.getByLabel('Column for calculation 1', { exact: true }).selectOption({ label: 'total_amount' });

  await page.getByRole('button', { name: 'Bar chart', exact: true }).click();
  await page.getByLabel('Horizontal axis', { exact: true }).selectOption('name');
  await page.getByRole('checkbox', { name: 'Total total_amount' }).check();

  // Live preview of the selected node, and its generated SQL.
  await page.getByRole('complementary', { name: 'Node settings' }).getByRole('button', { name: 'Preview' }).click();
  const preview = page.getByRole('region', { name: 'Preview results' });
  await expect(preview.getByRole('img', { name: /Bar chart of Total total_amount by name/ })).toBeVisible();
  await expect(page.getByLabel('Generated SQL')).toContainText('SELECT');

  await page.getByRole('button', { name: 'Save report' }).click();
  const save = page.getByRole('dialog', { name: 'Save report' });
  await save.getByLabel('Report name').fill('Revenue chart');
  await save.getByRole('button', { name: 'Save & view report' }).click();

  await expect(page.getByRole('heading', { name: 'Revenue chart' })).toBeVisible();
  // One bar per customer; the chart's accessible name describes what it plots.
  await expect(page.getByRole('img', { name: 'Bar chart of Total total_amount by name (12 categories)' })).toBeVisible();
  await expect(page.locator('.chart-wrap canvas')).toBeVisible();
});

test('a median in the visual node builder is the middle value of each group', async ({ page }) => {
  await signIn(page);
  await page.goto(connectionUrl);
  await page.getByRole('link', { name: /Visual node builder/ }).click();

  await page.getByLabel('Start from table').selectOption('orders');
  await page.getByRole('button', { name: 'Summarise', exact: true }).click();
  await page.getByRole('button', { name: 'Add grouping' }).click();
  await page.getByLabel('Group column 1', { exact: true }).selectOption({ label: 'status' });
  await page.getByLabel('Calculation 1', { exact: true }).selectOption({ label: 'Median (middle value)' });
  await page.getByLabel('Column for calculation 1', { exact: true }).selectOption({ label: 'total_amount' });

  await page.getByRole('complementary', { name: 'Node settings' }).getByRole('button', { name: 'Preview' }).click();
  const preview = page.getByRole('region', { name: 'Preview results' });
  await expect(preview).toContainText('Median total_amount');
  // percentile_cont(0.5) per status over the seeded orders (Cancelled 21 rows, Pending 44, Shipped 175).
  for (const [status, median] of [['Cancelled', '259.75'], ['Pending', '276'], ['Shipped', '268']]) {
    await expect(preview.getByRole('row', { name: new RegExp(`${status}\\s+${median}\\b`) })).toBeVisible();
  }
  await expect(page.getByLabel('Generated SQL')).toContainText('percentile_cont(0.5)');
});

test('reports are listed on the database and the session survives a fresh login', async ({ page }) => {
  await signIn(page);
  await page.goto(connectionUrl);
  await expect(page.getByRole('link', { name: 'Revenue by customer', exact: true })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Revenue chart', exact: true })).toBeVisible();
  await page.getByRole('radio', { name: 'Scheduled' }).click();
  await expect(page.getByRole('link', { name: 'Revenue chart', exact: true })).toBeHidden();

  await page.getByRole('button', { name: 'Log out' }).click();
  await expect(page).toHaveURL(/\/login/);
  await page.goto(connectionUrl);
  await expect(page).toHaveURL(/\/login\?returnUrl=/);
});
