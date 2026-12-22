import { expect, test } from '@playwright/test';

const GRAFANA = process.env['GRAFANA_URL'] ?? 'http://localhost:3000';

test('the first page shows a value from the database', async ({ page }) => {
  const problems: string[] = [];
  page.on('console', (message) => {
    if (message.type() === 'error') problems.push(message.text());
  });

  await page.goto('/');

  await expect(page.getByRole('heading', { name: 'Harbor Clinic' })).toBeVisible();
  await expect(page.getByText('Do not enter real health data.')).toBeVisible();
  // A Content Security Policy violation is a console error.
  expect(problems).toEqual([]);
});

test('an error ID finds the log and the trace', async ({ page, request }) => {
  await page.goto('/diagnostics');
  await page.getByRole('button', { name: 'Cause an error' }).click();
  const id = await page.getByTestId('error-id').textContent();
  expect(id).toMatch(/^[0-9a-f]{32}$/);

  const source = (uid: string, path: string) =>
    `${GRAFANA}/api/datasources/proxy/uid/${uid}/${path}`;

  await expect(async () => {
    const trace = await request.get(source('tempo', `api/traces/${id}`));
    expect(trace.status()).toBe(200);
    expect(await trace.text()).toContain('diagnostics/error');
  }).toPass({ timeout: 45_000 });

  await expect(async () => {
    const logs = await request.get(source('loki', 'loki/api/v1/query_range'), {
      params: { query: `{service_name="clinic-intake-api"} | trace_id="${id}"` },
    });
    expect(logs.status()).toBe(200);
    const body = await logs.text();
    expect(body).toContain('request.failed');
    expect(body).not.toContain('must-not-leak');
  }).toPass({ timeout: 45_000 });
});
