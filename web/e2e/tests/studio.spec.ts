import { expect, Locator, Page, test } from '@playwright/test';
import { checkAxe, create, run, signIn, startAsPatient } from './staff.js';

const formTitle = `Sleep ${run}`;

const view = (page: Page, name: string) => page.getByRole('button', { name, exact: true }).click();

async function add(inside: Locator, type: string, text: string): Promise<void> {
  await inside.getByLabel('Type').last().selectOption({ label: type });
  await inside.getByLabel('Text', { exact: true }).last().fill(text);
  await inside.getByRole('button', { name: 'Add', exact: true }).last().click();
}

test('an admin builds a conditional question without JSON, and a patient sees it', async ({
  page,
  browser,
}) => {
  await signIn(page);
  await create(page, 'form', formTitle, `sleep-${run}`);
  const sections = page.getByRole('list', { name: 'Sections', exact: true });
  await add(page.locator('main'), 'Section', 'Your sleep');
  const items = page.getByRole('list', { name: 'Items of Your sleep' });
  const inSection = sections.getByRole('listitem').filter({ has: items });
  await add(inSection, 'Yes or no', 'Do you sleep well?');
  await add(inSection, 'One choice', 'What wakes you up?');
  await expect(page.getByRole('button', { name: /What wakes you up\? One choice/ })).toBeFocused();
  for (const option of ['Pain', 'Noise']) {
    await page.getByLabel('New option').fill(option);
    await page.getByLabel('New option').press('Enter');
  }
  const wakes = items.getByRole('listitem').filter({ hasText: 'What wakes you up?' });
  await wakes.getByRole('button', { name: 'Add a condition' }).click();
  await checkAxe(page);

  // Publishing says what is missing, at the item.
  await page.getByRole('button', { name: 'Publish' }).click();
  await expect(items.getByText('A condition is not complete.')).toBeVisible();
  await wakes.getByLabel('Question', { exact: true }).selectOption('Do you sleep well?');
  await wakes.getByLabel('Answer', { exact: true }).selectOption('No');

  await view(page, 'Preview');
  const wakesYou = page.getByRole('radiogroup', { name: /What wakes you up/ });
  await expect(wakesYou).toHaveCount(0);
  await page.getByRole('radio', { name: 'No', exact: true }).check();
  await expect(wakesYou).toBeVisible();
  await checkAxe(page);

  await page.getByRole('button', { name: 'Publish' }).click();
  await expect(page.getByRole('status')).toContainText('Version 1 is active');
  const patient = await startAsPatient(browser, formTitle, 'Your sleep');
  await patient.getByRole('radio', { name: 'No', exact: true }).check();
  await patient.getByRole('radio', { name: 'Noise' }).check();
  await patient.getByRole('radio', { name: 'Yes', exact: true }).check();
  await expect(patient.getByRole('radio', { name: 'Noise' })).toHaveCount(0);

  await view(page, 'Edit');
  await page.getByRole('button', { name: 'Move up: What wakes you up?' }).click();
  await expect(page.getByRole('button', { name: 'Move up: What wakes you up?' })).toBeFocused();
  await view(page, 'Changes');
  await expect(page.getByRole('heading', { name: 'Changes since version 1' })).toBeVisible();
  await expect(page.getByText('Another position in the same list')).toBeVisible();
  await checkAxe(page);
  // The condition now refers to a later question, and the check finds it.
  await page.getByRole('button', { name: 'Check', exact: true }).click();
  await expect(page.getByRole('alert')).toContainText('only to an earlier question');
  await page.getByRole('button', { name: 'what-wakes-you-up' }).click();
  await expect(page.getByRole('button', { name: /^What wakes you up/ })).toBeFocused();
  await checkAxe(page);
});

test('the studio shows and previews a seeded form with a shared section', async ({ page }) => {
  await page.setViewportSize({ width: 1400, height: 900 });
  await signIn(page);
  await page.getByRole('link', { name: 'Cardiology intake' }).click();
  await expect(page.getByRole('button', { name: /^Medications Shared section/ })).toBeVisible();
  const preview = page.getByRole('complementary', { name: 'Preview' });
  await expect(preview.getByText('Do you take any medication?')).toBeVisible();
  await expect(page.getByText('Not saved')).toHaveCount(0);
  await checkAxe(page);
  await view(page, 'Changes');
  await expect(page.getByText('This draft is the same as version')).toBeVisible();
});

test('the studio stays usable with long words, half numbers, and problems far down', async ({
  page,
}) => {
  await signIn(page);
  await create(page, 'form', `Limits ${run}`, `limits-${run}`);
  await add(page.locator('main'), 'Section', 'W'.repeat(200));
  const items = page.getByRole('list', { name: /^Items of W/ });
  const inSection = page
    .getByRole('list', { name: 'Sections', exact: true })
    .getByRole('listitem')
    .filter({ has: items });
  await add(inSection, 'Whole number', 'X'.repeat(200));

  // A browser shows "12e" but gives no value for it, so the draft would silently not have it.
  const maximum = page.getByLabel('Maximum');
  await maximum.pressSequentially('12e');
  await maximum.blur();
  await expect(page.getByRole('status')).toContainText('That was not complete');
  await expect(maximum).toHaveValue('');

  // A question without a text, so that the check fails while the page is far from its top.
  await page.getByLabel('Text', { exact: true }).first().fill('');
  await page.evaluate(() => scrollTo(0, document.body.scrollHeight));
  await page.getByRole('button', { name: 'Check', exact: true }).click();
  await expect(page.getByText('Correct these problems')).toBeInViewport();

  for (const name of ['Edit', 'Preview', 'Changes']) {
    await view(page, name);
    await checkAxe(page);
    const extra = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    );
    expect(extra, `${name} scrolls sideways`).toBeLessThanOrEqual(0);
  }
});
