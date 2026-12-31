// Critical flows (from the Phase 3 plan):
//   register → connect a database → build a report (wizard + visual builder) → schedule it.
// Runs against the seeded sample schema in docker/seed/postgres (customers / orders / …).
import { generateKeyPairSync } from 'node:crypto';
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
  await dialog.getByLabel('Time (24h, UTC)').fill('06:00');
  await dialog.getByLabel(/Recipients/).fill('finance@example.test, not-an-email');
  await dialog.getByRole('button', { name: 'Save schedule' }).click();
  await expect(dialog.getByText('Not a valid email address: not-an-email')).toBeVisible();
  await dialog.getByRole('button', { name: 'Remove not-an-email' }).click();
  await dialog.getByRole('button', { name: 'Save schedule' }).click();
  await expect(dialog).toBeHidden();
  await expect(page.getByText(/Scheduled · Monthly · 1st of the month · 06:00 UTC/)).toBeVisible();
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

test('area and scatter charts in the visual node builder', async ({ page }) => {
  await signIn(page);
  const settings = page.getByRole('complementary', { name: 'Node settings' });
  const preview = page.getByRole('region', { name: 'Preview results' });
  const saveAs = async (name: string) => {
    await page.getByRole('button', { name: 'Save report' }).click();
    const save = page.getByRole('dialog', { name: 'Save report' });
    await save.getByLabel('Report name').fill(name);
    await save.getByRole('button', { name: 'Save & view report' }).click();
    await expect(page.getByRole('heading', { name })).toBeVisible();
    await expect(page.locator('.chart-wrap canvas')).toBeVisible();
  };

  // Area: two calculations per month, stacked by default, then overlapping.
  await page.goto(connectionUrl);
  await page.getByRole('link', { name: /Visual node builder/ }).click();
  await page.getByLabel('Start from table').selectOption('orders');
  await page.getByRole('button', { name: 'Summarise', exact: true }).click();
  await page.getByRole('button', { name: 'Add grouping' }).click();
  await page.getByLabel('Group column 1', { exact: true }).selectOption({ label: 'order_date' });
  await page.getByLabel('Group by 1 as', { exact: true }).selectOption({ label: 'month' });
  await page.getByLabel('Calculation 1', { exact: true }).selectOption({ label: 'Average' });
  await page.getByLabel('Column for calculation 1', { exact: true }).selectOption({ label: 'total_amount' });
  await page.getByRole('button', { name: 'Add calculation' }).click();
  await page.getByLabel('Calculation 2', { exact: true }).selectOption({ label: 'Maximum' });
  await page.getByLabel('Column for calculation 2', { exact: true }).selectOption({ label: 'total_amount' });
  await page.getByRole('button', { name: 'Area chart', exact: true }).click();
  await page.getByLabel('Horizontal axis', { exact: true }).selectOption('order_date Month');
  await page.getByRole('checkbox', { name: 'Average total_amount' }).check();
  await page.getByRole('checkbox', { name: 'Maximum total_amount' }).check();
  await settings.getByRole('button', { name: 'Preview' }).click();
  await expect(preview.getByRole('img', { name: /^Stacked area chart of Average total_amount, Maximum total_amount by order_date Month/ })).toBeVisible();
  await page.getByLabel('Several values', { exact: true }).selectOption('overlapping');
  await saveAs('Order sizes');
  await expect(page.getByRole('img', { name: /^Area chart of Average total_amount, Maximum total_amount by order_date Month \(\d+ points\)$/ })).toBeVisible();

  // Scatter: units sold against price, one point per product, coloured by category.
  await page.goto(connectionUrl);
  await page.getByRole('link', { name: /Visual node builder/ }).click();
  await page.getByLabel('Start from table').selectOption('order_items');
  await page.getByRole('button', { name: /products · many : 1/ }).click();
  await page.getByRole('button', { name: 'Summarise', exact: true }).click();
  for (const [i, column] of ['name', 'category', 'unit_price'].entries()) {
    await page.getByRole('button', { name: 'Add grouping' }).click();
    await page.getByLabel(`Group column ${i + 1}`, { exact: true }).selectOption({ label: column });
  }
  await page.getByLabel('Calculation 1', { exact: true }).selectOption({ label: 'Total (sum)' });
  await page.getByLabel('Column for calculation 1', { exact: true }).selectOption({ label: 'quantity' });
  await page.getByRole('button', { name: 'Scatter chart', exact: true }).click();
  // Only numeric columns can be the axis.
  await expect(page.getByLabel('Horizontal axis', { exact: true }).getByRole('option', { name: 'category' })).toHaveCount(0);
  await page.getByLabel('Horizontal axis', { exact: true }).selectOption('unit_price');
  await page.getByRole('checkbox', { name: 'Total quantity' }).check();
  await page.getByLabel('Colour points by', { exact: true }).selectOption({ label: 'category' });
  const scatter = 'Scatter chart of Total quantity against unit_price, coloured by category (8 points)';
  await settings.getByRole('button', { name: 'Preview' }).click();
  await expect(preview.getByRole('img', { name: scatter })).toBeVisible();
  await saveAs('Price and units sold');
  await expect(page.getByRole('img', { name: scatter })).toBeVisible();
});

test('a box plot in the visual node builder', async ({ page }) => {
  await signIn(page);
  await page.goto(connectionUrl);
  await page.getByRole('link', { name: /Visual node builder/ }).click();
  await page.getByLabel('Start from table').selectOption('orders');
  await page.getByRole('button', { name: 'Box plot', exact: true }).click();
  await expect(page.getByText('Choose the column to group by.').first()).toBeVisible();
  await page.getByLabel('Group by', { exact: true }).selectOption('status');
  await page.getByRole('radio', { name: 'total_amount' }).check();

  await page.getByRole('complementary', { name: 'Node settings' }).getByRole('button', { name: 'Preview' }).click();
  const preview = page.getByRole('region', { name: 'Preview results' });
  const box = 'Box plot of total_amount by status (3 groups)';
  await expect(preview.getByRole('img', { name: box })).toBeVisible();
  // Minimum, percentile_cont(0.25 / 0.5 / 0.75) and maximum of the seeded orders.
  await expect(preview.getByRole('row', { name: /Cancelled\s+46\s+164\s+259\.75\s+351\.25\s+473\.5/ })).toBeVisible();

  await page.getByRole('button', { name: 'Save report' }).click();
  const save = page.getByRole('dialog', { name: 'Save report' });
  await save.getByLabel('Report name').fill('Order size spread');
  await save.getByRole('button', { name: 'Save & view report' }).click();
  await expect(page.getByRole('heading', { name: 'Order size spread' })).toBeVisible();
  await expect(page.getByRole('img', { name: box })).toBeVisible();
  await expect(page.locator('.chart-wrap canvas')).toBeVisible();
  // Hovering anywhere over a group shows its numbers.
  await page.getByRole('img', { name: box }).hover();
  await expect(page.locator('.chart-wrap')).toContainText(/Pending.*Upper quartile: /);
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

test('sign out everywhere asks first, then signs this browser out', async ({ page }) => {
  await signIn(page);
  await page.getByRole('navigation').getByRole('link', { name: 'Profile & security' }).click();
  const open = page.getByRole('button', { name: 'Sign out everywhere' });
  await open.click();
  const dialog = page.getByRole('dialog', { name: 'Sign out everywhere?' });
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(dialog).toBeHidden();

  await open.click();
  await dialog.getByRole('button', { name: 'Sign out everywhere' }).click();
  await expect(page).toHaveURL(/\/login/);
  await page.goto('/account');
  await expect(page).toHaveURL(/\/login\?returnUrl=/);

  await signIn(page); // the password still works
});

// Snowflake: no account is needed for the form itself. Nothing here signs in to Snowflake (a
// wrong passphrase is refused before any connection is tried); the live checks belong to
// snowflake-real-account-verification-and-docs.
test('the Snowflake connection form: account fields and key pair sign-in', async ({ page }) => {
  const passphrase = `e2e-${run}`;
  const { privateKey, publicKey } = generateKeyPairSync('rsa', {
    modulusLength: 2048,
    publicKeyEncoding: { type: 'spki', format: 'pem' },
    privateKeyEncoding: { type: 'pkcs8', format: 'pem', cipher: 'aes-256-cbc', passphrase },
  });
  const keyFile = (name: string, text: string) => ({ name, mimeType: 'application/x-pem-file', buffer: Buffer.from(text) });

  await signIn(page);
  await page.goto('/databases/new');
  await page.getByRole('radio', { name: /Snowflake/ }).click();

  // Account-based: no host, port or SSH tunnel.
  await expect(page.getByLabel('Server host')).toHaveCount(0);
  await expect(page.getByLabel('Port')).toHaveCount(0);
  await expect(page.getByText('SSH tunnelling is available for PostgreSQL and MySQL connections')).toBeVisible();

  await page.getByLabel('Connection name').fill('Snowflake Sales');
  await page.getByLabel('Account identifier').fill('myorg-myaccount.snowflakecomputing.com');
  await page.getByLabel('Username').fill('svc_reports');
  await page.getByRole('button', { name: 'Save connection' }).click();
  await expect(page.getByText('not the host name')).toBeVisible();
  await expect(page.getByText('Enter the warehouse.')).toBeVisible();

  await page.getByLabel('Account identifier').fill('myorg-myaccount');
  await page.getByLabel('Warehouse').fill('REPORTING_WH');
  await page.getByRole('textbox', { name: 'Database', exact: true }).fill('SALES');
  await page.getByLabel('Schema').fill('PUBLIC');
  await page.getByLabel('Role').fill('REPORTER');

  // Key pair: the public key is the wrong file; the encrypted private key needs its passphrase.
  await page.getByRole('radio', { name: 'Key pair' }).click();
  await expect(page.getByLabel('Password')).toHaveCount(0);
  await page.getByLabel('Private key file').setInputFiles(keyFile('rsa_key.pub', publicKey));
  await expect(page.getByText('That is a public key')).toBeVisible();
  await page.getByLabel('Private key file').setInputFiles(keyFile('rsa_key.p8', privateKey));
  await expect(page.getByText('rsa_key.p8 · sent when you test or save')).toBeVisible();
  await expect(page.getByText('The key is encrypted: enter its passphrase.')).toBeVisible();

  // A wrong passphrase is refused by the server before it tries to connect, next to the field.
  await page.getByLabel('Key passphrase').fill('not-the-passphrase');
  await page.getByRole('button', { name: 'Test connection' }).click();
  await expect(page.getByText("The passphrase doesn't open the private key").first()).toBeVisible();

  await page.getByLabel('Key passphrase').fill(passphrase);
  await page.getByRole('button', { name: 'Save connection' }).click();
  await expect(page.getByRole('heading', { name: 'Snowflake Sales' })).toBeVisible();
  await expect(page.getByText('myorg-myaccount.snowflakecomputing.com').first()).toBeVisible();
  const snowflakeUrl = new URL(page.url()).pathname;

  // The details name the account settings and the sign-in, never the key.
  await page.getByRole('tab', { name: 'Details' }).click();
  await expect(page.getByText('REPORTING_WH')).toBeVisible();
  await expect(page.getByText('private key stored encrypted')).toBeVisible();
  await expect(page.locator('body')).not.toContainText('PRIVATE KEY');

  // Editing keeps the stored key; switching back to a password needs one.
  await page.goto(`${snowflakeUrl}/edit`);
  await expect(page.getByLabel('Account identifier')).toHaveValue('myorg-myaccount');
  await expect(page.getByLabel('Role')).toHaveValue('REPORTER');
  await expect(page.getByRole('radio', { name: 'Key pair' })).toHaveAttribute('aria-checked', 'true');
  await expect(page.getByText('A key is stored. Choose a file only to replace it.')).toBeVisible();
  await page.getByRole('radio', { name: 'Password' }).click();
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByText('Enter the password.')).toBeVisible();
  await page.getByRole('radio', { name: 'Key pair' }).click();
  await page.getByLabel('Warehouse').fill('BIG_WH');
  await page.getByRole('button', { name: 'Save changes' }).click();
  await expect(page.getByRole('heading', { name: 'Snowflake Sales' })).toBeVisible();
  await page.getByRole('tab', { name: 'Details' }).click();
  await expect(page.getByText('BIG_WH')).toBeVisible();
  await expect(page.getByText('private key stored encrypted')).toBeVisible();
});

