import AxeBuilder from '@axe-core/playwright';
import { Browser, expect, Page } from '@playwright/test';

/** Each run makes its own forms and sections, so the seeded ones stay as other tests expect them. */
export const run = Date.now().toString(36);

const FIRST_PAGE = { admin: 'Forms and sections', clinician: 'Submitted forms' };

export async function signIn(page: Page, role: keyof typeof FIRST_PAGE = 'admin'): Promise<void> {
  await page.goto('/');
  await page.getByRole('link', { name: 'Staff' }).click();
  await page.getByLabel('Email address').fill(`${role}@example.org`);
  await page.getByLabel('Password').fill('local-staff');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: FIRST_PAGE[role] })).toBeVisible();
}

export async function create(
  page: Page,
  kind: 'form' | 'shared section',
  title: string,
  slug: string,
): Promise<void> {
  await page.goto('/admin');
  await page.getByLabel('Title').fill(title);
  await page.getByLabel(/Name in addresses/).fill(slug);
  await page.getByRole('button', { name: `Create a ${kind}` }).click();
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible();
}

/** A new patient with an own browser. */
export async function startAsPatient(
  browser: Browser,
  form: string,
  firstSection: string,
): Promise<Page> {
  const page = await (await browser.newContext()).newPage();
  await page.goto('/');
  await page.getByRole('button', { name: form }).click();
  await expect(page.getByRole('heading', { level: 1, name: firstSection })).toBeVisible();
  return page;
}

export async function checkAxe(page: Page): Promise<void> {
  expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([]);
}
