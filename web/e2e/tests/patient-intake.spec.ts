import AxeBuilder from '@axe-core/playwright';
import { expect, Page, test } from '@playwright/test';

/** Runs on a phone-sized screen, and checks each page that the patient sees. */
async function checkPage(page: Page, heading: string): Promise<void> {
  const title = page.getByRole('heading', { level: 1, name: heading });
  await expect(title).toBeVisible();
  await expect(title).toBeFocused();
  await expect(page).toHaveTitle(`${heading} – Clinic Intake (demo)`);
  await expect(page.getByText('Do not enter real health data.')).toBeVisible();

  const { violations } = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(violations.map(({ id, nodes }) => [id, nodes.map((node) => node.html)])).toEqual([]);

  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  );
  expect(overflow).toBe(0);
}

async function start(page: Page, form: string): Promise<void> {
  await page.goto('/');
  await page.getByRole('button', { name: form }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'About you' })).toBeVisible();
}

const choose = (page: Page, question: string | RegExp, option: string) =>
  page.getByRole('radiogroup', { name: question }).getByRole('radio', { name: option }).check();
const tick = (page: Page, question: string | RegExp, option: string) =>
  page.getByRole('group', { name: question }).getByRole('checkbox', { name: option }).check();
const next = (page: Page) => page.getByRole('button', { name: 'Continue' }).click();
const saved = (page: Page) => expect(page.getByTestId('save-state')).toHaveText('Saved');

test('a patient completes the Cardiology form', async ({ page }) => {
  await start(page, 'Cardiology intake');

  await checkPage(page, 'About you');
  await page.getByLabel(/date of birth/i).fill('1970-05-04');
  await next(page);

  await checkPage(page, 'Symptoms');
  await page.getByRole('textbox').first().fill('A check of my heart');
  await choose(page, /heart symptoms in/, 'Yes');
  await tick(page, /Which of these have you had/, 'Chest pain');
  await choose(page, /rest/i, 'Yes');
  await next(page);

  await checkPage(page, 'Lifestyle');
  await expect(page.getByLabel(/cigarettes/)).toBeHidden();
  await choose(page, 'Do you smoke?', 'Yes');
  await page.getByLabel(/cigarettes/).fill('ten');
  await expect(page.getByTestId('save-state')).toHaveText('Not saved: answers with an error');
  await next(page);
  await expect(page.getByText('Enter a whole number, such as 12.')).toBeVisible();
  await expect(page.getByLabel(/cigarettes/)).toBeFocused();
  await checkAxe(page);
  await page.getByLabel(/cigarettes/).fill('10');
  await next(page);

  await completeMedications(page);
  await checkPage(page, 'Check your answers');
  await page.getByRole('button', { name: 'Send to the clinic' }).click();
  await checkPage(page, 'Thank you. The clinic has your answers.');
  await expect(page.getByText('4 May 1970')).toBeVisible();

  // A submitted form stays readable, and nothing in it can change.
  await page.reload();
  await checkPage(page, 'Thank you. The clinic has your answers.');
  await expect(page.getByRole('link', { name: 'Change' })).toHaveCount(0);
});

test('a patient leaves the Dermatology form, returns, and completes it', async ({ page }) => {
  await start(page, 'Dermatology intake');
  await page.getByLabel(/date of birth/i).fill('1988-11-30');
  await next(page);

  await checkPage(page, 'Your skin problem');
  await choose(page, /want us to look at/, 'mole');
  await tick(page, /Where is it/, 'Face');
  await choose(page, /size, shape/, 'Yes');
  await page.getByLabel(/How wide/).fill('4,5');
  await saved(page);

  await page.reload();
  await expect(page.getByLabel(/How wide/)).toHaveValue('4.5');
  await page.goto('/');
  await checkAxe(page);
  await page.getByRole('link', { name: 'Continue' }).click();
  await expect(page.getByLabel(/date of birth/i)).toHaveValue('1988-11-30');
  await next(page);
  await next(page);

  await checkPage(page, 'Your history');
  await page.goto('/intake/review');
  await checkPage(page, 'Check your answers');
  await page.getByRole('button', { name: 'Send to the clinic' }).click();
  await expect(page.locator('#problems')).toBeFocused();
  await page.getByRole('link', { name: 'Change Your history' }).click();
  await choose(page, /cancer/i, 'No');
  await next(page);
  await completeMedications(page);
  await page.getByRole('button', { name: 'Send to the clinic' }).click();
  await expect(page.getByRole('heading', { name: 'Thank you.' })).toBeVisible();
});

test('a birth date cannot be in the future', async ({ page }) => {
  await start(page, 'Dermatology intake');
  const date = page.getByLabel(/date of birth/i);
  await date.fill('2999-01-01');
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page.getByText('Enter a date that is not in the future.')).toBeVisible();
  await expect(date).toBeFocused();
  await date.fill('1988-11-30');
  await next(page);
  await expect(page.getByRole('heading', { level: 1, name: 'About you' })).toHaveCount(0);
});

test('answers survive a lost connection', async ({ page, context }) => {
  await start(page, 'Dermatology intake');
  await context.setOffline(true);
  await page.getByLabel(/date of birth/i).fill('1988-11-30');
  await expect(page.getByText('Your last answers are not saved.')).toBeVisible();
  await checkAxe(page);
  // The next step needs no connection.
  await next(page);
  await choose(page, /want us to look at/, 'Acne');

  await context.setOffline(false);
  await saved(page);
  await page.reload();
  await expect(page.getByRole('radio', { name: 'Acne' })).toBeChecked();
});

test('a second tab gets the answers of the first', async ({ page, context }) => {
  await start(page, 'Dermatology intake');
  const second = await context.newPage();
  await second.goto('/intake/1');
  await second.getByLabel(/date of birth/i).fill('1977-07-07');
  await saved(second);

  await page.getByLabel(/date of birth/i).fill('1988-11-30');
  await expect(page.getByText('This form changed in another window.')).toBeVisible();
  await expect(page.getByLabel(/date of birth/i)).toHaveValue('1977-07-07');
});

test('a double click on Continue moves one step', async ({ page }) => {
  await start(page, 'Dermatology intake');
  await page.getByLabel(/date of birth/i).fill('1988-11-30');
  await page.getByRole('button', { name: 'Continue' }).dblclick();
  await expect(page.getByRole('heading', { level: 1, name: 'Your skin problem' })).toBeVisible();
  await expect(page.getByText('Choose an answer.')).toHaveCount(0);
});

test('a slow press on Continue works when the last field has an error', async ({ page }) => {
  await start(page, 'Cardiology intake');
  await page.getByLabel(/date of birth/i).fill('1970-05-04');
  const height = page.getByLabel(/tall/);
  await height.fill('ten');
  await page.getByRole('button', { name: 'Continue' }).click({ delay: 200 });
  await expect(height).toBeFocused();
  await expect(height).toHaveAccessibleDescription(/Enter a whole number/);
});

test('an incomplete date is an error, even when the question is optional', async ({
  page,
  browserName,
}) => {
  test.skip(browserName === 'webkit', 'Its date field on Linux ignores the keyboard.');
  await start(page, 'Dermatology intake');
  await page.getByLabel(/date of birth/i).fill('1988-11-30');
  await next(page);
  const date = page.getByLabel(/When did you first notice it/);
  await date.focus();
  await page.keyboard.type('05');
  await page.getByLabel(/How much does it itch/).focus();
  await expect(page.getByText('Enter a complete date.')).toBeVisible();
  await date.fill('2020-05-01');
  await expect(page.getByText('Enter a complete date.')).toHaveCount(0);
  await date.fill('');
  await expect(page.getByText('Enter a complete date.')).toHaveCount(0);
});

test('an error on the review disappears after the patient leaves it', async ({ page }) => {
  await start(page, 'Dermatology intake');
  await completeDermatology(page);
  await page.route('**/submit', (route) => route.fulfill({ status: 500, json: { traceId: 'a1' } }));
  await page.getByRole('button', { name: 'Send to the clinic' }).click();
  await expect(page.getByTestId('error-id')).toBeVisible();
  await page.getByRole('link', { name: 'Back' }).click();
  await next(page);
  await checkPage(page, 'Check your answers');
  await expect(page.getByTestId('error-id')).toHaveCount(0);
});

test('a browser without a session finds the way to the forms', async ({ page }) => {
  await page.goto('/intake/2');
  await checkPage(page, 'You have no open form');
});

async function completeDermatology(page: Page): Promise<void> {
  await page.goto('/intake/1');
  await page.getByLabel(/date of birth/i).fill('1988-11-30');
  await next(page);
  await choose(page, /want us to look at/, 'Acne');
  await tick(page, /Where is it/, 'Face');
  await next(page);
  await choose(page, /cancer/i, 'No');
  await next(page);
  await completeMedications(page);
}

async function completeMedications(page: Page): Promise<void> {
  await checkPage(page, 'Medications');
  await choose(page, 'Do you take any medication?', 'No');
  await choose(page, /Are you allergic/, 'No');
  await next(page);
}

test('a patient finds a medication, and types a name when the search fails', async ({ page }) => {
  await start(page, 'Dermatology intake');
  await page.goto('/intake/4');
  await expect(page.getByRole('heading', { level: 1, name: 'Medications' })).toBeVisible();
  await choose(page, 'Do you take any medication?', 'Yes');
  const field = page.getByRole('textbox', { name: 'Which medication do you take?' });
  await field.fill('metformin');
  await expect(page.getByText('4 results')).toBeVisible();
  await checkAxe(page);
  await page.getByRole('button', { name: 'metformin 20 MG Oral Tablet' }).click();
  await expect(page.getByText('Added metformin 20 MG Oral Tablet.')).toBeVisible();
  await expect(field).toBeFocused();

  await page.route('**/api/lookups/**', (route) => route.abort());
  await field.fill('My blue pill');
  await expect(page.getByText('The search is unavailable.')).toBeVisible();
  await saved(page);

  // The typed name counts, although nobody pressed the button to add it.
  await page.reload();
  const answers = page.getByRole('list', { name: /Your answers to/ }).getByRole('listitem');
  await expect(answers).toContainText(['metformin 20 MG Oral Tablet', 'My blue pill']);
  await checkPage(page, 'Medications');
  await page.getByRole('button', { name: 'Remove My blue pill' }).click();
  await expect(answers).toHaveCount(1);
  await saved(page);
});

async function checkAxe(page: Page): Promise<void> {
  const { violations } = await new AxeBuilder({ page }).analyze();
  expect(violations.map(({ id, nodes }) => [id, nodes.map((node) => node.html)])).toEqual([]);
}
