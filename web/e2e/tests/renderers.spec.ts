import type { FormDefinition, FormItem, ResponseItem } from '@clinic-intake/form-engine';
import AxeBuilder from '@axe-core/playwright';
import { APIRequestContext, expect, Page, test } from '@playwright/test';

/** What a patient sees of one question. The order counts too. */
interface Shown {
  readonly id: string;
  readonly label: string;
  readonly fields: readonly string[];
}

/** The two clients have the same IDs, but share no component. */
async function shownIn(page: Page): Promise<readonly Shown[]> {
  return page.locator('main').evaluate((main) => {
    const text = (element: Element | null | undefined) =>
      (element?.textContent ?? '').replaceAll(/\s+/g, ' ').trim();
    return [
      ...main.querySelectorAll('input:not([type=radio],[type=checkbox]),textarea,fieldset'),
    ].map((field) => ({
      id: field.id,
      label: text(
        field.matches('fieldset')
          ? field.querySelector('legend')
          : main.querySelector(`label[for="${CSS.escape(field.id)}"]`),
      ),
      fields: field.matches('fieldset')
        ? [...field.querySelectorAll('input')].map(
            (input) =>
              `${input.type} ${text(input.closest('label'))}${input.checked ? ' (chosen)' : ''}`,
          )
        : [
            `${field.tagName} ${field.getAttribute('type') ?? ''} ${(field as HTMLInputElement).value}`,
          ],
    }));
  });
}

/** Answers that make each conditional question appear: "yes" everywhere, and all options. */
function fullAnswers(items: readonly FormItem[]): ResponseItem[] {
  return items.flatMap((item): ResponseItem[] => {
    const { linkId } = item;
    if (item.type === 'group') return [{ linkId, item: fullAnswers(item.item ?? []) }];
    if (item.type === 'boolean') return [{ linkId, answer: [{ valueBoolean: true }] }];
    if (item.type === 'integer') return [{ linkId, answer: [{ valueInteger: 10 }] }];
    if (item.type === 'choice') {
      const options = item.answerOption ?? [];
      return [{ linkId, answer: [...(item.repeats ? options : options.slice(0, 1))] }];
    }
    return [];
  });
}

async function save(
  request: APIRequestContext,
  answers: (definition: FormDefinition) => ResponseItem[],
) {
  const current = await request.get('/api/responses/current');
  const { formVersionId } = (await current.json()) as { formVersionId: string };
  const version = await request.get(`/api/form-versions/${formVersionId}`);
  const reply = await request.put('/api/responses/current/answers', {
    headers: { 'If-Match': current.headers()['etag'] ?? '' },
    data: { answers: answers((await version.json()) as FormDefinition) },
  });
  expect(reply.status(), await reply.text()).toBeLessThan(300);
}

for (const title of ['Cardiology intake', 'Dermatology intake']) {
  test(`both clients show the same questions of "${title}"`, async ({ page }) => {
    const forms = (await (await page.request.get('/api/forms')).json()) as {
      id: string;
      title: string;
    }[];
    const formId = forms.find((form) => form.title === title)?.id;
    await page.request.post('/api/responses', { data: { formId } });

    const counts: number[] = [];
    for (const answers of [() => [], (form: FormDefinition) => fullAnswers(form.item)]) {
      await save(page.request, answers);

      await page.goto('/react/');
      await expect(page.getByRole('heading', { level: 1, name: title })).toBeFocused();
      await expect(page.getByText('cannot show this question')).toHaveCount(0);
      const inReact = await shownIn(page);
      const { violations } = await new AxeBuilder({ page }).analyze();
      expect(violations.map(({ id, nodes }) => [id, nodes.map((node) => node.html)])).toEqual([]);

      const inAngular: Shown[] = [];
      const sections = await page.getByRole('heading', { level: 2 }).allTextContents();
      for (const [index, section] of sections.entries()) {
        await page.goto(`/intake/${String(index + 1)}`);
        await expect(page.getByRole('heading', { level: 1, name: section })).toBeVisible();
        inAngular.push(...(await shownIn(page)));
      }

      expect(inReact).toEqual(inAngular);
      counts.push(inReact.length);
    }
    // The second round must have more questions, or it tests nothing.
    expect(counts[1]).toBeGreaterThan(counts[0] ?? 0);
  });
}

test('a patient sends a form with the React client', async ({ page }) => {
  const problems: string[] = [];
  page.on('console', (message) => {
    if (message.type() === 'error') problems.push(message.text());
  });
  await page.goto('/react/');
  await page.getByRole('button', { name: 'Dermatology intake' }).click();
  await page.getByRole('button', { name: 'Send to the clinic' }).click();
  await expect(page.locator('[aria-invalid=true]').first()).toBeFocused();

  // Answers every open question until no error is left. New answers can show new questions.
  for (let round = 0; round < 10; round++) {
    const wrong = page.locator('.question:has(.error)');
    if ((await wrong.count()) === 0) break;
    const question = wrong.first();
    if ((await question.locator('input[type=radio],input[type=checkbox]').count()) > 0) {
      await question.locator('input').last().check();
    } else if ((await question.locator('input[type=date]').count()) > 0) {
      await question.locator('input').fill('1980-02-03');
    } else if ((await question.locator('[inputmode]').count()) > 0) {
      await question.locator('input').fill('5');
    } else {
      await question.locator('input,textarea').fill('An invented answer');
    }
  }
  await page.getByRole('button', { name: 'Send to the clinic' }).click();
  await expect(page.getByRole('heading', { level: 1, name: /Thank you/ })).toBeFocused();
  expect(problems).toEqual([]);
});
