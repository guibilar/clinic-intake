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

test('one visit counts once in each measurement', async ({ page }) => {
  const names: string[] = [];
  page.on('request', (request) => {
    if (!request.url().endsWith('/api/client-errors')) return;
    const { vitals } = request.postDataJSON() as { vitals: { name: string }[] };
    names.push(...vitals.map(({ name }) => name));
  });
  const library = page.waitForResponse(/web-vitals|chunk-/);
  await page.goto('/');
  await library;
  await page.getByRole('button', { name: 'Cardiology intake' }).click();
  await expect(page.getByRole('heading', { name: 'About you' })).toBeVisible();
  // Three times, because the browser ignores a shift directly after the click.
  for (let time = 0; time < 3; time++) {
    for (const state of ['hidden', 'visible']) {
      await page.evaluate((visibilityState) => {
        Object.defineProperty(document, 'visibilityState', {
          value: visibilityState,
          configurable: true,
        });
        document.dispatchEvent(new Event('visibilitychange', { bubbles: true }));
      }, state);
    }
    // The page jumps, so the value of the layout shift changes. The library collects it for up to a second.
    await page.evaluate(() => {
      const box = document.createElement('div');
      box.style.height = '200px';
      document.body.prepend(box);
    });
    await page.waitForTimeout(1200);
  }
  expect(names).toContain('CLS');
  expect(names).toEqual([...new Set(names)]);
});
