import { expect, test } from '@playwright/test';

test('a client cannot choose the ID of its trace', async ({ request }) => {
  const chosen = 'a'.repeat(32);
  const response = await request.post('/api/diagnostics/error', {
    headers: { traceparent: `00-${chosen}-${'b'.repeat(16)}-00` },
  });
  const { traceId } = (await response.json()) as { traceId: string };
  expect(traceId).toMatch(/^[0-9a-f]{32}$/);
  expect(traceId).not.toBe(chosen);
});

test('a request that is too large gets a problem with a code', async ({ request }) => {
  const response = await request.post('/api/workspace', { data: 'x'.repeat(600 * 1024) });
  expect(response.status()).toBe(413);
  expect(await response.json()).toMatchObject({ code: 'request_too_large' });
});

test('a missing file is not found, and an API path with a file name reaches the API', async ({
  request,
}) => {
  expect((await request.get('/missing.png')).status()).toBe(404);
  expect((await request.get('/favicon.ico')).status()).toBe(200);
  expect(await (await request.get('/api/missing.js')).json()).toMatchObject({ code: 'not_found' });
});

test('a link still works after a new release removed its script', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'Harbor Clinic' })).toBeVisible();

  const reports: string[] = [];
  page.on('request', (request) => {
    if (request.url().endsWith('/api/client-errors')) reports.push(request.postData() ?? '');
  });
  await page.route('**/chunk-*.js', (route) => route.fulfill({ status: 404 }), { times: 1 });
  await page.evaluate(() => {
    history.pushState({}, '', '/diagnostics');
    dispatchEvent(new PopStateEvent('popstate'));
  });

  await expect(page.getByRole('heading', { name: 'Diagnostics' })).toBeVisible();
  // The page solved it, so it is no error to report.
  expect(reports.filter((report) => !report.includes('"errors":[]'))).toEqual([]);
});
