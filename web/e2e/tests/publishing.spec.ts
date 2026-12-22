import { expect, Page, test } from '@playwright/test';
import { checkAxe, create, run, signIn, startAsPatient } from './staff.js';

const formTitle = `Eye test ${run}`;

const question = (linkId: string, text: string) => ({ linkId, type: 'string', text });
const section = (linkId: string, ...item: object[]) => ({
  linkId,
  type: 'group',
  text: 'Your eyes',
  item,
});

async function publish(page: Page, items: object[]): Promise<void> {
  await page.getByRole('button', { name: 'JSON', exact: true }).click();
  await page.getByLabel('Questions, as JSON').fill(JSON.stringify(items));
  await page.getByRole('button', { name: 'Publish' }).click();
}

test('an admin adds a question for new patients, and takes it back', async ({ page, browser }) => {
  await signIn(page);
  await expect(page.getByRole('link', { name: 'Medications' })).toBeVisible();
  await checkAxe(page);
  await create(page, 'form', formTitle, `eyes-${run}`);
  await publish(page, [section('eyes')]);
  await expect(page.getByRole('alert')).toContainText('A field is missing');
  await publish(page, [section('eyes', question('glasses', 'Do you wear glasses?'))]);
  await expect(page.getByRole('status')).toHaveText(
    'Version 1 is active. New patients get it now.',
  );
  await checkAxe(page);
  const early = await startAsPatient(browser, formTitle, 'Your eyes');

  await publish(page, [
    section('eyes', question('glasses', 'Do you wear glasses?'), question('pain', 'Any pain?')),
  ]);
  await expect(page.getByRole('status')).toContainText('Version 2 is active');

  await early.reload();
  await expect(early.getByLabel(/glasses/)).toBeVisible();
  await expect(early.getByLabel(/pain/)).toHaveCount(0);
  await expect(
    (await startAsPatient(browser, formTitle, 'Your eyes')).getByLabel(/pain/),
  ).toBeVisible();

  await page.getByRole('button', { name: 'Make active: version 1' }).click();
  await expect(page.getByRole('status')).toContainText('Version 1 is active');
  await expect(
    (await startAsPatient(browser, formTitle, 'Your eyes')).getByLabel(/pain/),
  ).toHaveCount(0);
});

test('a new version of a shared section reaches its forms in one action', async ({ page }) => {
  await signIn(page);
  await create(page, 'shared section', `Lenses ${run}`, `lenses-${run}`);
  const address = page.url();
  await publish(page, [question('lenses', 'Do you wear lenses?')]);
  await expect(page.getByRole('status')).toContainText('Version 1 is published');
  await create(page, 'form', `Lens test ${run}`, `lens-test-${run}`);
  await publish(page, [
    {
      linkId: 'lenses-section',
      type: 'group',
      extension: [
        {
          url: 'https://example.org/clinic-intake/fhir/shared-section',
          valueCanonical: `https://example.org/clinic-intake/sections/lenses-${run}|1`,
        },
      ],
    },
  ]);
  await expect(page.getByRole('status')).toContainText('Version 1 is active');

  await page.goto(address);
  await expect(page.getByText('Forms with an older version')).toHaveCount(0);
  await publish(page, [question('lenses', 'Do you wear soft lenses?')]);
  await expect(page.getByText('uses version 1')).toBeVisible();
  // The form opens in the same editor, which must not keep anything of the section.
  await page.getByRole('link', { name: `lens-test-${run}` }).click();
  const heading = page.getByRole('heading', { level: 1, name: `Lens test ${run}` });
  await expect(heading).toBeFocused();
  await expect(page.getByText('uses version 1')).toHaveCount(0);
  await expect(page.getByText('Active', { exact: true })).toBeVisible();
  await page.goBack();
  await page.getByRole('button', { name: 'Update all of these forms' }).click();
  await expect(page.getByRole('status')).toContainText(`in: lens-test-${run}.`);
  await expect(page.getByText('uses version 1')).toHaveCount(0);
});

test('an address of a form that does not exist says so', async ({ page }) => {
  await signIn(page);
  await page.goto('/admin/forms/00000000-0000-0000-0000-000000000000');
  await expect(page.getByText('This page does not exist.')).toBeVisible();
  await checkAxe(page);
});

test('an editor keeps its text when another admin or the end of the session stops a save', async ({
  page,
  browser,
}) => {
  await signIn(page);
  await create(page, 'form', `Draft ${run}`, `draft-${run}`);
  const other = await (await browser.newContext()).newPage();
  await signIn(other);
  await other.goto(page.url());
  await other.getByLabel('Title').fill('Changed by the other admin');
  await other.getByRole('button', { name: 'Save draft' }).click();
  await expect(other.getByRole('status')).toContainText('The draft is saved');

  await page.getByLabel('Title').fill('My title');
  await page.getByRole('button', { name: 'Save draft' }).click();
  await expect(page.getByRole('alert')).toContainText('Another admin changed this draft');
  await expect(page.getByLabel('Title')).toHaveValue('My title');
  await page.getByRole('button', { name: 'Load the new draft' }).click();
  await expect(page.getByLabel('Title')).toHaveValue('Changed by the other admin');

  await page.getByLabel('Title').fill('My second title');
  await page.context().clearCookies();
  await page.getByRole('button', { name: 'Save draft' }).click();
  await expect(page.getByText('Your session ended.')).toBeVisible();
  await page.getByLabel('Email address').fill('admin@example.org');
  await page.getByLabel('Password').fill('local-staff');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible();
  await expect(page.getByLabel('Title')).toHaveValue('My second title');
  await page.getByRole('button', { name: 'Save draft' }).click();
  await expect(page.getByRole('status')).toContainText('The draft is saved');
});

test('a clinician cannot open the editor', async ({ page }) => {
  await page.goto('/admin');
  await page.getByLabel('Email address').fill('clinician@example.org');
  await page.getByLabel('Password').fill('wrong');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('alert')).toContainText('not correct');
  await page.getByLabel('Password').fill('local-staff');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'You have no access' })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Forms and sections' })).toHaveCount(0);

  // An address of an editor has no editor for a clinician, and leaving it must still work.
  await page.goto('/admin/forms/00000000-0000-0000-0000-000000000000');
  await expect(page.getByRole('heading', { name: 'You have no access' })).toBeFocused();
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeFocused();
});
