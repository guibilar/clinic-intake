import { readFile } from 'node:fs/promises';
import { expect, test } from '@playwright/test';
import { checkAxe, create, run, signIn, startAsPatient } from './staff.js';

const title = `Chest check ${run}`;
const items = [
  {
    linkId: 'chest',
    type: 'group',
    text: 'Your chest',
    item: [
      {
        linkId: 'pain',
        type: 'boolean',
        text: 'Do you have chest pain?',
        extension: [
          {
            url: 'https://example.org/clinic-intake/fhir/flag-rule',
            extension: [
              { url: 'operator', valueCode: '=' },
              { url: 'answer', valueBoolean: true },
              { url: 'severity', valueCode: 'important' },
              { url: 'message', valueString: 'Patient reports chest pain' },
            ],
          },
        ],
      },
    ],
  },
];

test('a clinician reviews a submitted form, and an admin finds that in the audit log', async ({
  page,
  browser,
}) => {
  test.slow();
  await signIn(page);
  await create(page, 'form', title, `chest-${run}`);
  await page.getByRole('button', { name: 'JSON', exact: true }).click();
  await page.getByLabel('Questions, as JSON').fill(JSON.stringify(items));
  await page.getByRole('button', { name: 'Publish' }).click();
  await expect(page.getByRole('status')).toContainText('Version 1 is active');

  // The other system is dead, and the patient notices nothing.
  await page.goto('/admin/integrations');
  const behaviour = page.getByLabel('Behaviour of Health record system');
  await behaviour.selectOption('Fails');
  await expect(page.getByRole('status')).toHaveText('Changed.');

  const patient = await startAsPatient(browser, title, 'Your chest');
  await patient.getByRole('radio', { name: 'Yes' }).check();
  await patient.getByRole('button', { name: 'Continue' }).click();
  await patient.getByRole('button', { name: 'Send' }).click();
  await expect(patient.getByRole('heading', { name: 'Thank you' })).toBeVisible();

  await page.getByRole('button', { name: 'Refresh' }).click();
  const delivery = page.getByRole('listitem').filter({ hasText: `chest-${run}` });
  await expect(delivery).toContainText('Waiting after attempt 1', { timeout: 15_000 });
  await expect(delivery).toContainText('The system answered with the code 503.');
  await checkAxe(page);
  await behaviour.selectOption('Works normally');
  // Without a reload, and without help.
  await expect(delivery).toContainText('Delivered', { timeout: 30_000 });
  await page.goBack();

  // The clinician sees the question as the patient saw it, and not as it is now.
  await page.getByRole('button', { name: 'JSON', exact: true }).click();
  await page
    .getByLabel('Questions, as JSON')
    .fill(JSON.stringify(items).replace('Do you have chest pain?', 'Does your chest hurt?'));
  await page.getByRole('button', { name: 'Publish' }).click();
  await expect(page.getByRole('status')).toContainText('Version 2 is active');

  const clinician = await (await browser.newContext()).newPage();
  await signIn(clinician, 'clinician');
  await clinician.getByLabel('Form', { exact: true }).selectOption({ label: title });
  await clinician.getByLabel('Flags').selectOption('important');
  await expect(clinician.getByRole('status')).toHaveText('1 form');
  await expect(clinician.getByText('1 important')).toBeVisible();
  await expect(clinician.getByText('Patient reports chest pain')).toHaveCount(0);
  await checkAxe(clinician);
  const list = clinician.url();

  await clinician.getByRole('link', { name: title }).click();
  await expect(clinician.getByRole('heading', { level: 1, name: title })).toBeFocused();
  await expect(clinician.getByText('Patient reports chest pain')).toBeVisible();
  await expect(clinician.getByText('Do you have chest pain?').first()).toBeVisible();
  await checkAxe(clinician);

  await clinician.getByRole('button', { name: 'Mark as reviewed' }).click();
  await expect(clinician.getByRole('status')).toContainText('Reviewed by Demo clinician');
  await expect(clinician.getByRole('status')).toBeFocused();
  const download = clinician.waitForEvent('download');
  await clinician.getByRole('button', { name: 'Download as FHIR' }).click();
  const file = await download;
  expect(file.suggestedFilename()).toMatch(/^response-[0-9A-F]{8}\.json$/);
  const resource = JSON.parse(await readFile(await file.path(), 'utf8')) as { status: string };
  expect(resource.status).toBe('completed');

  await clinician.getByRole('link', { name: 'All submitted forms' }).click();
  await expect(clinician).toHaveURL(list);
  await expect(clinician.getByText('Reviewed by Demo clinician')).toBeVisible();

  await page.goto('/admin');
  await page.getByRole('link', { name: 'Audit log' }).click();
  const entries = page.getByRole('listitem').filter({ hasText: `chest-${run}` });
  await expect(entries).toContainText([
    'Demo clinician exported the answers',
    'Demo clinician marked a submitted form as reviewed',
    'Demo clinician read the answers',
    'Demo admin published a form',
    'A patient submitted a form',
    'Demo admin published a form',
  ]);
  await checkAxe(page);

  // An admin cannot open the answers of a patient.
  await page.goto('/clinic/responses/00000000-0000-0000-0000-000000000000');
  await expect(page.getByRole('heading', { name: 'You have no access' })).toBeFocused();
  await checkAxe(page);
  await page.getByRole('link', { name: 'Forms and sections' }).click();
  await expect(page.getByRole('heading', { name: 'Forms and sections' })).toBeVisible();
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeFocused();
});
