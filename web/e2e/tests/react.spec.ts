import { expect, Page, test } from '@playwright/test';

/** What can go wrong around the form in the React client. The questions are in renderers.spec.ts. */

const heading = (page: Page) => page.getByRole('heading', { level: 1 });
const send = (page: Page) => page.getByRole('button', { name: 'Send to the clinic' }).click();
const birthDate = (page: Page) => page.getByLabel('What is your date of birth?');

async function start(page: Page, form = 'Dermatology intake'): Promise<void> {
  await page.goto('/react/');
  await page.getByRole('button', { name: form }).click();
  await expect(heading(page)).toHaveText(form);
}

/** Answers every question that needs an answer. */
async function complete(page: Page): Promise<void> {
  await send(page);
  for (let round = 0; round < 10; round++) {
    const wrong = page.locator('.question:has(.error)').first();
    if (!(await wrong.isVisible())) return;
    const field = wrong.locator('input, textarea').first();
    const type = await field.getAttribute('type');
    if (type === 'radio' || type === 'checkbox') await wrong.locator('input').last().check();
    else if (type === 'date') await field.fill('1980-02-03');
    else await field.fill((await field.getAttribute('inputmode')) ? '5' : 'Invented');
  }
}

test('a form counts once when the reply to it gets lost', async ({ page }) => {
  await start(page);
  await complete(page);
  await page.route(
    '**/submit',
    async (route) => {
      await route.fetch();
      await route.abort();
    },
    { times: 1 },
  );
  await send(page);
  await expect(page.getByRole('alert')).toContainText('connection');
  await send(page);
  await expect(heading(page)).toHaveText(/Thank you/);
});

test('a save counts when its reply gets lost', async ({ page }) => {
  await start(page);
  await complete(page);
  await page.route(
    '**/answers',
    async (route) => {
      await route.fetch();
      await route.abort();
    },
    { times: 1 },
  );
  await send(page);
  await expect(page.getByRole('alert')).toContainText('connection');
  await send(page);
  await expect(heading(page)).toHaveText(/Thank you/);
});

test('the Enter key in a field does not send the form', async ({ page }) => {
  await start(page);
  await complete(page);
  await page.locator('textarea').first().waitFor();
  await birthDate(page).press('Enter');
  await page.waitForTimeout(500);
  await expect(heading(page)).toHaveText('Dermatology intake');
});

test('the page warns before it loses answers', async ({ page }) => {
  await start(page);
  await birthDate(page).fill('1980-02-03');
  const question = page.waitForEvent('dialog');
  const leave = page.getByRole('link', { name: 'Main client' }).click({ noWaitAfter: true });
  const dialog = await question;
  expect(dialog.type()).toBe('beforeunload');
  await dialog.dismiss();
  await leave;
  await expect(birthDate(page)).toHaveValue('1980-02-03');
});

test('a closed form, or one from another window, has a way forward', async ({ page, context }) => {
  await start(page);
  await complete(page);
  const other = await context.newPage();
  await other.goto('/react/');
  // It continues the open form, and the patient can choose another one.
  await expect(heading(other)).toHaveText('Dermatology intake');
  await other.getByRole('button', { name: 'Choose another form' }).click();
  await other.getByRole('button', { name: 'Cardiology intake' }).click();
  await expect(heading(other)).toHaveText('Cardiology intake');
  // A page in the background draws only once per second, and the test waits for each picture.
  await page.bringToFront();
  await send(page);
  await expect(page.getByRole('alert')).toContainText('another window');
  await page.getByRole('button', { name: 'Load it again' }).click();
  await expect(heading(page)).toHaveText('Cardiology intake');

  await context.clearCookies();
  await complete(page);
  await send(page);
  await expect(page.getByRole('alert')).toContainText('closed');
  await page.getByRole('button', { name: 'See the forms' }).click();
  await expect(page.getByRole('button', { name: 'Dermatology intake' })).toBeVisible();
});

test('a required question that this client does not know explains why the form cannot go', async ({
  page,
}) => {
  await page.route('**/api/form-versions/*', async (route) => {
    const reply = await route.fetch();
    const body = (await reply.text()).replace('"type":"date"', '"type":"attachment"');
    await route.fulfill({ response: reply, body });
  });
  await start(page);
  await send(page);
  await expect(page.locator('#question-birth-date .error')).toBeVisible();
});

test('a field with an error has a red border', async ({ page }) => {
  await start(page);
  const border = () => birthDate(page).evaluate((field) => getComputedStyle(field).borderColor);
  const before = await border();
  await send(page);
  expect(await border()).not.toBe(before);
});
