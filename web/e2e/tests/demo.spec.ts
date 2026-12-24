import { expect, Page, test } from '@playwright/test';
import { checkAxe } from './staff.js';

/** The public demo, as a visitor sees it. It needs the default DEMO_WORKSPACES=true. */
const choose = (page: Page, question: string | RegExp, option: string) =>
  page.getByRole('radiogroup', { name: question }).getByRole('radio', { name: option }).check();
const next = (page: Page) => page.getByRole('button', { name: 'Continue' }).click();
const section = (page: Page, name: string) =>
  expect(page.getByRole('heading', { level: 1, name })).toBeVisible();
const role = (page: Page, name: string) =>
  page.getByRole('navigation').getByRole('link', { name, exact: true });
const guide = (page: Page) => page.locator('app-guide');
/** A phone closes the guide when it opens a page. */
const open = async (page: Page) => {
  const heading = guide(page).getByRole('heading');
  if (!(await heading.isVisible())) await guide(page).locator('summary').click();
  await expect(heading).toBeVisible();
};
const nextStep = async (page: Page, title: string) => {
  await open(page);
  await guide(page).getByRole('button', { name: 'Next step' }).click();
  await expect(guide(page).getByRole('heading', { name: title })).toBeFocused();
};

async function start(page: Page): Promise<void> {
  await page.goto('/');
  await page.getByRole('button', { name: 'Start the demo' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Harbor Clinic' })).toBeVisible();
}

async function checkPage(page: Page): Promise<void> {
  await checkAxe(page);
  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  );
  expect(overflow).toBe(0);
}

/** Answers only what Cardiology intake requires, until the section Lifestyle. */
async function toLifestyle(page: Page): Promise<void> {
  await section(page, 'About you');
  await page.getByLabel(/date of birth/i).fill('1980-03-02');
  await next(page);
  await section(page, 'Symptoms');
  await page.getByLabel(/main reason/).fill('A check of my heart');
  await choose(page, /heart symptoms in/, 'No');
  await next(page);
  await section(page, 'Lifestyle');
}

async function finish(page: Page): Promise<void> {
  await next(page);
  await section(page, 'Medications');
  await choose(page, /take any medication/, 'No');
  await choose(page, /allergic to any/, 'No');
  await next(page);
  await page.getByRole('button', { name: 'Send to the clinic' }).click();
  await section(page, 'Thank you. The clinic has your answers.');
}

test('a visitor follows the guide through the whole demo story', async ({ page }) => {
  test.setTimeout(120_000);
  const sleep = /Do you sleep well/;
  await page.goto('/');
  await section(page, 'Forms that a clinic changes without a developer');
  await checkPage(page);
  await start(page);

  // 1. Different forms
  await expect(guide(page).getByRole('heading', { name: 'One application' })).toBeVisible();
  await checkPage(page);
  await page.getByRole('button', { name: 'Dermatology intake' }).click();
  await section(page, 'About you');
  await expect(page.getByRole('main').getByText('Dermatology intake')).toBeVisible();
  await page.getByRole('link', { name: 'Clinic Intake' }).click();
  await page.getByRole('button', { name: 'Cardiology intake' }).click();

  // 2. Follow-up questions
  await toLifestyle(page);
  await nextStep(page, 'Questions that follow an answer');
  await expect(page.getByLabel(/cigarettes/)).toHaveCount(0);
  await choose(page, 'Do you smoke?', 'Yes');
  await page.getByLabel(/cigarettes/).fill('5');
  await expect(page.getByTestId('save-state')).toHaveText('Saved');

  // 3. An admin changes the form
  await nextStep(page, 'An admin changes the form');
  await guide(page).getByRole('link', { name: 'Open the forms as the admin' }).click();
  await section(page, 'Forms and sections');
  await expect(role(page, 'Admin')).toHaveAttribute('aria-current', 'true');
  await checkPage(page);
  await page.getByRole('link', { name: 'Cardiology intake' }).click();
  await page.getByRole('button', { name: /^Lifestyle/ }).click();
  const add = page.getByRole('group', { name: 'Add to “Lifestyle”' });
  await add.getByLabel('Type').selectOption('Yes or no');
  await add.getByLabel('Text').fill('Do you sleep well?');
  await add.getByRole('button', { name: 'Add' }).click();
  await page.getByRole('button', { name: 'Publish' }).click();
  await expect(page.locator('app-editor').getByRole('status')).toContainText('is active');

  // 4. The open form keeps its version
  await nextStep(page, 'An open form keeps its version');
  await guide(page).getByRole('link', { name: 'Go back to the patient' }).click();
  await page.getByRole('link', { name: 'Continue' }).click();
  await toLifestyle(page);
  await expect(page.getByLabel(/cigarettes/)).toHaveValue('5');
  await expect(page.getByText(sleep)).toHaveCount(0);
  await finish(page);
  await page.getByRole('link', { name: 'Back to the start' }).click();
  await page.getByRole('button', { name: 'Cardiology intake' }).click();
  await toLifestyle(page);
  await expect(page.getByText(sleep)).toBeVisible();

  // 5. A clinician reads
  await nextStep(page, 'A clinician reads the answers');
  await guide(page)
    .getByRole('link', { name: /as the clinician/ })
    .click();
  await section(page, 'Submitted forms');
  await expect(page.locator('app-response-list li a')).toHaveCount(4);
  await page.locator('app-response-list li a').first().click();
  await expect(page.getByRole('term').filter({ hasText: 'Do you smoke?' })).toBeVisible();
  await page.getByRole('button', { name: 'Mark as reviewed' }).click();
  await expect(page.getByText(/Reviewed by Demo clinician/)).toBeVisible();

  // 6. The admin takes the change back
  await nextStep(page, 'The admin takes the change back');
  await guide(page).getByRole('link', { name: 'Open the forms as the admin' }).click();
  await page.getByRole('link', { name: 'Cardiology intake' }).click();
  await page
    .getByRole('button', { name: /^Make active/ })
    .first()
    .click();
  await expect(page.locator('app-editor').getByRole('status')).toContainText('is active');

  // 7. Another system fails
  await nextStep(page, 'Another system fails');
  await guide(page).getByRole('link', { name: 'Open Integrations as the admin' }).click();
  await section(page, 'Integrations');
  await page.getByLabel('Behaviour of Health record system').selectOption('Fails');
  await role(page, 'Patient').click();
  await page.getByRole('button', { name: 'Cardiology intake' }).click();
  await toLifestyle(page);
  await expect(page.getByText(sleep)).toHaveCount(0);
  await choose(page, 'Do you smoke?', 'No');
  await finish(page);
  await open(page);
  await guide(page).getByRole('link', { name: 'Open Integrations as the admin' }).click();
  // The newest is first. The page can also show the moment of an attempt, and an earlier form can wait too.
  const deliveries = page.getByRole('list', { name: 'Deliveries' }).getByRole('listitem');
  await expect(deliveries.first()).toContainText(/Waiting|On its way/);
  await page.getByLabel('Behaviour of Health record system').selectOption('Works normally');
  await expect(page.getByText('No delivery waits.')).toBeVisible({ timeout: 60_000 });
  await checkPage(page);
});

test('a visitor keeps the clinic after a reload, and can delete it', async ({ page }) => {
  await start(page);
  await guide(page).getByRole('button', { name: 'Next step' }).click();
  await page.reload();
  await expect(page.getByRole('heading', { level: 1, name: 'Harbor Clinic' })).toBeVisible();
  await expect(guide(page).getByText('Guide: step 2 of 7')).toBeVisible();

  page.on('dialog', (dialog) => void dialog.accept());
  await guide(page).getByRole('button', { name: 'Delete it now' }).click();
  await expect(page.getByRole('alert')).toContainText('Your demo clinic ended');
  await checkPage(page);
  await page.getByRole('button', { name: 'Start the demo' }).click();
  await expect(guide(page).getByText('Guide: step 1 of 7')).toBeVisible();
});

test('the end of the clinic during a visit brings the visitor back to the start', async ({
  page,
}) => {
  await start(page);
  await role(page, 'Admin').click();
  await page.getByRole('link', { name: 'Cardiology intake' }).click();
  await section(page, 'Cardiology intake');
  await page.getByLabel('Title').fill('My title');
  await page.context().clearCookies();
  await page.getByRole('button', { name: 'Save draft' }).click();
  await expect(page.getByRole('alert')).toContainText('Your demo clinic ended');
  await page.getByRole('button', { name: 'Start the demo' }).click();
  await expect(page).toHaveURL('/');
  await expect(page.getByRole('heading', { level: 1, name: 'Harbor Clinic' })).toBeVisible();
});

test('a link to a staff page asks for the role, and changes that are not saved stay', async ({
  page,
}) => {
  await page.goto('/admin');
  await expect(page).toHaveTitle('Start – Clinic Intake (demo)');
  await page.getByRole('button', { name: 'Start the demo' }).click();
  await expect(page).toHaveTitle('Forms and sections – Clinic Intake (demo)');
  await page.getByRole('button', { name: 'Continue as the admin' }).click();
  await page.getByRole('link', { name: 'Dermatology intake' }).click();
  await section(page, 'Dermatology intake');
  await page.getByLabel('Title').fill('My title');

  page.once('dialog', (dialog) => void dialog.dismiss());
  await role(page, 'Clinician').click();
  await expect(page.getByLabel('Title')).toHaveValue('My title');
  await expect(role(page, 'Admin')).toHaveAttribute('aria-current', 'true');

  const other = await page.context().newPage();
  await other.goto('/as/clinician');
  await section(other, 'Submitted forms');
  await page.bringToFront();
  await page.getByRole('button', { name: 'Save draft' }).click();
  await expect(page.getByText('You changed your role in another tab.')).toBeVisible();
  await page.getByRole('button', { name: 'Continue as the admin' }).click();
  await expect(page.getByLabel('Title')).toHaveValue('My title');
  await page.getByRole('button', { name: 'Save draft' }).click();
  await expect(page.locator('app-editor').getByRole('status')).toContainText('The draft is saved');
});

test('two visitors do not see each other', async ({ page, browser }) => {
  await start(page);
  await role(page, 'Admin').click();
  await page.getByLabel('Title').fill('Only mine');
  await page.getByLabel(/Name in addresses/).fill('only-mine');
  await page.getByRole('button', { name: 'Create a form' }).click();
  await section(page, 'Only mine');

  const other = await (await browser.newContext()).newPage();
  await start(other);
  await role(other, 'Admin').click();
  await section(other, 'Forms and sections');
  await expect(other.getByRole('link', { name: 'Cardiology intake' })).toBeVisible();
  await expect(other.getByRole('link', { name: 'Only mine' })).toHaveCount(0);
  await other.goto(page.url());
  await expect(other.getByText('This page does not exist.')).toBeVisible();
});

test('the React client starts and shares the same clinic', async ({ page }) => {
  await page.goto('/react/');
  await page.getByRole('button', { name: 'Start the demo' }).click();
  await expect(page.getByRole('button', { name: 'Dermatology intake' })).toBeVisible();
  await checkPage(page);
  await page.getByRole('link', { name: 'Main client' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Harbor Clinic' })).toBeVisible();
});
