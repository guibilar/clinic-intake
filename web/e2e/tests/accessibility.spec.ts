import { expect, Page, test } from '@playwright/test';

/** The parts of docs/16-accessibility.md that axe cannot find and a script can. */

const heading = (page: Page) => page.getByRole('heading', { level: 1 });

/** Goes on with Tab until the focus is on the element. Every stop must be visible, with a visible mark. */
async function tabTo(page: Page, wanted: ReturnType<Page['locator']>): Promise<void> {
  for (let i = 0; i < 60; i++) {
    await page.keyboard.press('Tab');
    const stop = await page.evaluate(() => {
      const element = document.activeElement as HTMLElement;
      const box = element.getBoundingClientRect();
      const style = getComputedStyle(element);
      const top = document.elementFromPoint(box.x + box.width / 2, box.y + box.height / 2);
      return {
        what: element.outerHTML.slice(0, 120),
        inPage: element !== document.body,
        hasOutline: style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) >= 2,
        isOnScreen: box.bottom > 0 && box.top < innerHeight && box.width > 0,
        isCovered: !(top && (element.contains(top) || top.contains(element))),
      };
    });
    if (stop.inPage) {
      expect(stop, stop.what).toMatchObject({
        hasOutline: true,
        isOnScreen: true,
        isCovered: false,
      });
    }
    if (await wanted.evaluate((element) => element === document.activeElement)) return;
  }
  throw new Error('Tab does not reach the element.');
}

/** Answers one question, with the keys that its field needs. */
async function answer(page: Page, field: ReturnType<Page['locator']>): Promise<void> {
  // The page moved the focus to the first question with an error, but not into a group of options.
  if (!(await field.evaluate((element) => element === document.activeElement))) {
    await tabTo(page, field);
  }
  const error = page.locator('[id^=question-][id$=-error]').first();
  const old = await error.getAttribute('id');
  const type = await field.getAttribute('type');
  if (type === 'radio' || type === 'checkbox') await page.keyboard.press('Space');
  else if (type === 'date') await page.keyboard.type('02031980');
  else if (await field.getAttribute('inputmode')) await page.keyboard.type('5');
  else await page.keyboard.type('An invented answer');
  await expect(page.locator(`#${old ?? ''}`)).toHaveCount(0);
}

for (const start of ['/', '/react/']) {
  test(`a patient completes a form with the keyboard only, from ${start}`, async ({ page }) => {
    await page.goto(start);
    const form = page.getByRole('button', { name: 'Dermatology intake' });
    await expect(form).toBeVisible();
    // The React client moves the focus to its heading, and a Tab before that is lost.
    if (start === '/react/') await expect(heading(page)).toBeFocused();
    await tabTo(page, form);
    await page.keyboard.press('Enter');
    await expect(
      page.getByRole('radio').or(page.locator('input[type=date]')).first(),
    ).toBeVisible();

    const done = page.getByText('The clinic has your answers', { exact: false });
    const go = page.getByRole('button', { name: /^(Continue|Send to the clinic)$/ });
    const errors = page.locator('[id^=question-][id$=-error]');
    for (let round = 0; round < 40 && !(await done.isVisible()); round++) {
      const id = (await errors.count()) > 0 ? await errors.first().getAttribute('id') : null;
      if (id !== null) {
        // The ID of a question with options is on its group, and else on its field.
        const question = page.locator(`#${id.replace(/-error$/, '')}`);
        const field = question.locator('input').or(question.and(page.locator('input, textarea')));
        await answer(page, field.first());
        continue;
      }
      const before = await heading(page).textContent();
      await tabTo(page, go);
      await page.keyboard.press('Enter');
      await expect(async () => {
        const isNewPage = (await heading(page).textContent()) !== before;
        expect(isNewPage || (await errors.count()) > 0).toBe(true);
      }).toPass({ timeout: 5000 });
    }
    await expect(done).toBeVisible();
    await expect(heading(page)).toBeFocused();
  });
}

test.describe('the text stays readable', () => {
  /** Text that is cut off, or makes the page scroll sideways. */
  const problems = (page: Page) =>
    page.evaluate(() => {
      const root = document.documentElement;
      const cut = [...document.querySelectorAll<HTMLElement>('main *, header *')].filter(
        (element) =>
          !element.closest('.visually-hidden') &&
          !element.matches('input, textarea, select') &&
          getComputedStyle(element).overflow !== 'visible' &&
          (element.scrollWidth > element.clientWidth + 1 ||
            element.scrollHeight > element.clientHeight + 1),
      );
      return {
        sideways: root.scrollWidth - root.clientWidth,
        cut: cut.map((element) => element.outerHTML.slice(0, 100)),
      };
    });
  const pages = [
    '/',
    '/intake/1',
    '/intake/2',
    '/intake/3',
    '/intake/4',
    '/intake/review',
    '/react/',
  ];

  for (const [name, width, css] of [
    ['on 320 pixels, which is a zoom of 400%', 320, ''],
    ['with a text size of 200%', 640, 'html { font-size: 200% !important; }'],
    [
      'with wide text spacing',
      412,
      '* { line-height: 1.5 !important; letter-spacing: 0.12em !important; word-spacing: 0.16em !important; } p { margin-bottom: 2em !important; }',
    ],
  ] as const) {
    test(name, async ({ page }) => {
      await page.setViewportSize({ width, height: 800 });
      await page.goto('/');
      await page.getByRole('button', { name: 'Cardiology intake' }).click();
      await expect(heading(page)).toHaveText('About you');
      for (const path of pages) {
        await page.goto(path);
        await expect(heading(page)).toBeVisible();
        if (css) await page.addStyleTag({ content: css });
        expect(await problems(page), path).toEqual({ sideways: 0, cut: [] });
      }
    });
  }
});

test('a screen reader hears when the answers are saved', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Dermatology intake' }).click();
  const status = page.locator('.progress').getByRole('status');
  await expect(heading(page)).toHaveText('About you');
  await page.locator('input[type=date]').fill('1980-02-03');
  await expect(status).toHaveText('Saved');
  await page.route('**/api/responses/current/answers', (route) => route.abort());
  await page.locator('input[type=date]').fill('1980-02-04');
  await expect(page.getByRole('alert')).toContainText('not saved');
});

test('the structure tells a screen reader where it is', async ({ page }) => {
  await page.goto('/');
  await page.getByRole('button', { name: 'Cardiology intake' }).click();
  await expect(heading(page)).toHaveText('About you');

  await expect(page.locator('html')).toHaveAttribute('lang', 'en');
  await expect(page.getByRole('main')).toHaveCount(1);
  await expect(page.getByRole('banner')).toHaveCount(1);
  for (const path of ['/', '/intake/1', '/intake/2', '/intake/review', '/react/']) {
    await page.goto(path);
    await expect(heading(page)).toHaveCount(1);
    const levels = await page
      .locator('h1, h2, h3, h4')
      .evaluateAll((all) => all.map((element) => Number(element.tagName.slice(1))));
    levels.forEach((level, index) => {
      expect(level - (levels[index - 1] ?? 0), `${path}: ${levels.join()}`).toBeLessThanOrEqual(1);
    });
  }
});

for (const colorScheme of ['light', 'dark'] as const) {
  test(`the borders of fields and the focus mark are visible in the ${colorScheme} theme`, async ({
    page,
  }) => {
    await page.emulateMedia({ colorScheme });
    await page.goto('/');
    await page.getByRole('button', { name: 'Cardiology intake' }).click();
    await expect(heading(page)).toHaveText('About you');
    for (const path of ['/intake/1', '/intake/2', '/react/']) {
      await page.goto(path);
      await expect(heading(page)).toBeFocused();
      await page.keyboard.press('Tab');
      const contrasts = await page.evaluate(() => {
        const luminance = (color: string) => {
          const [r = 0, g = 0, b = 0] = (color.match(/[\d.]+/g) ?? []).map((part) => {
            const value = Number(part) / 255;
            return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
          });
          return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        };
        const page = luminance(getComputedStyle(document.body).backgroundColor);
        const contrast = (color: string) => {
          const own = luminance(color);
          return (Math.max(own, page) + 0.05) / (Math.min(own, page) + 0.05);
        };
        const fields = document.querySelectorAll(
          '.option, textarea, input:not([type=radio], [type=checkbox])',
        );
        return [
          ...[...fields].map((field) => contrast(getComputedStyle(field).borderTopColor)),
          contrast(getComputedStyle(document.activeElement ?? document.body).outlineColor),
        ];
      });
      expect(contrasts.length).toBeGreaterThan(1);
      expect(Math.min(...contrasts), path).toBeGreaterThanOrEqual(3);
    }
  });
}
