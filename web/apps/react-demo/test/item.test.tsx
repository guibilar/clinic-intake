import { FormDefinition, FormItem, ResponseItem } from '@clinic-intake/form-engine';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { useLayoutEffect } from 'react';
import { Items } from '../src/item';
import { Form, useForm } from '../src/use-form';

const item = (linkId: string, type: string, more: Partial<FormItem> = {}): FormItem => ({
  linkId,
  type: type as FormItem['type'],
  text: linkId,
  ...more,
});

let form: Form;
function Page({ definition, saved }: { definition: FormDefinition; saved: ResponseItem[] }) {
  const current = useForm(definition, saved);
  useLayoutEffect(() => {
    form = current;
  });
  return <Items items={definition.item} form={current} />;
}

function show(items: readonly FormItem[], saved: ResponseItem[] = []): void {
  const definition: FormDefinition = {
    resourceType: 'Questionnaire',
    url: 'https://example.org/test',
    version: '1',
    title: 'Test',
    status: 'active',
    extension: [],
    item: [item('s', 'group', { item: items })],
  };
  render(<Page definition={definition} saved={saved} />);
}

const answers = () => form.response[0]?.item ?? [];
const field = (name: string) =>
  screen.getByLabelText<HTMLInputElement>(new RegExp(name), { selector: 'input, textarea' });
const type = (name: string, value: string) => fireEvent.change(field(name), { target: { value } });

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

it('draws each question type, and keeps what the patient typed', () => {
  show([
    item('Name', 'string', { required: true }),
    item('Story', 'text'),
    item('Age', 'integer'),
    item('Width', 'decimal'),
    item('Day', 'date'),
    item('Read this', 'display'),
  ]);
  type('Name', 'Kim');
  type('Story', 'one\ntwo');
  type('Age', '40');
  type('Width', '4,50');
  type('Day', '2020-02-29');

  expect(answers().map(({ answer }) => answer?.[0])).toEqual([
    { valueString: 'Kim' },
    { valueString: 'one\ntwo' },
    { valueInteger: 40 },
    { valueDecimal: 4.5 },
    { valueDate: '2020-02-29' },
  ]);
  expect(field('Width').value).toBe('4,50');
  expect(screen.getByLabelText('Name')).toBe(field('Name'));
  expect(screen.getByLabelText('Age (optional)').getAttribute('inputmode')).toBe('numeric');
  expect(screen.getByText('Read this')).toBeTruthy();
});

it('shows a question only while its condition is true, and keeps its answer', () => {
  show([
    item('Smoke', 'boolean'),
    item('Per day', 'integer', {
      enableWhen: [{ question: 'Smoke', operator: '=', answerBoolean: true }],
    }),
  ]);
  expect(screen.queryByLabelText(/Per day/)).toBeNull();
  fireEvent.click(screen.getByLabelText('Yes'));
  type('Per day', '5');
  fireEvent.click(screen.getByLabelText('No'));
  expect(screen.queryByLabelText(/Per day/)).toBeNull();
  expect(answers()).toHaveLength(1);
  fireEvent.click(screen.getByLabelText('Yes'));
  expect(field('Per day').value).toBe('5');
  fireEvent.click(screen.getByRole('button', { name: /Clear/ }));
  expect(answers()).toEqual([]);
});

it('gives several answers in the order of the form', () => {
  const option = (code: string) => ({ valueCoding: { code, display: code.toUpperCase() } });
  show([item('Where', 'choice', { repeats: true, answerOption: [option('a'), option('b')] })]);
  fireEvent.click(screen.getByLabelText('B'));
  fireEvent.click(screen.getByLabelText('A'));
  expect(answers()[0]?.answer?.map(({ valueCoding }) => valueCoding?.code)).toEqual(['a', 'b']);
});

it('shows errors only after the first try to send', () => {
  show([item('Age', 'integer', { required: true })]);
  type('Age', 'ten');
  expect(field('Age').getAttribute('aria-invalid')).toBe('false');
  act(() => {
    form.showErrors();
  });
  const error = screen.getByText('Enter a whole number, such as 12.');
  expect(field('Age').getAttribute('aria-describedby')).toBe(error.id);
});

it('says so when it does not know a type', () => {
  show([item('Photo', 'attachment', { required: true })]);
  expect(screen.getByText(/cannot show this question/)).toBeTruthy();
  expect([...form.errors]).toEqual([['Photo', 'unsupported']]);
});

describe('the search', () => {
  const coding = {
    system: 'http://www.nlm.nih.gov/research/umls/rxnorm',
    code: '1',
    display: 'Aspirin',
  };
  const search = async (reply: () => Promise<unknown>, text: string) => {
    vi.useFakeTimers();
    const request = vi.fn<(path: string) => Promise<unknown>>(reply);
    vi.stubGlobal('fetch', request);
    type('Drug', text);
    await act(() => vi.advanceTimersByTimeAsync(400));
    return request;
  };

  it('adds a result, and counts the text in the field too', async () => {
    show([item('Drug', 'open-choice', { repeats: true })]);
    const request = await search(
      () => Promise.resolve(new Response(JSON.stringify({ available: true, results: [coding] }))),
      'aspirin',
    );
    expect(request.mock.calls.map(([path]) => path)).toEqual([
      '/api/lookups/medications?q=aspirin',
    ]);
    expect(screen.getByRole('status').textContent).toBe('1 result');

    fireEvent.click(screen.getByRole('button', { name: 'Aspirin' }));
    expect(document.activeElement).toBe(field('Drug'));
    type('Drug', 'My pill');
    expect(answers()[0]?.answer).toEqual([{ valueCoding: coding }, { valueString: 'My pill' }]);
    fireEvent.click(screen.getByRole('button', { name: /^Remove ?Aspirin/ }));
    expect(answers()[0]?.answer).toEqual([{ valueString: 'My pill' }]);
  });

  it('says when it does not work', async () => {
    show([item('Drug', 'open-choice')]);
    await search(() => Promise.reject(new Error('no network')), 'aspirin');
    expect(screen.getByRole('status').textContent).toContain('unavailable');
    expect(answers()[0]?.answer).toEqual([{ valueString: 'aspirin' }]);
  });
});

/** The exit criterion of the second client: every seeded form, with no unknown item. */
describe('the seeded forms', () => {
  const folder = join(import.meta.dirname, '../../../../contracts/forms');
  const files = readdirSync(folder, { recursive: true })
    .map(String)
    .filter((f) => f.endsWith('.json'));
  it.each(files)('draws %s', (file) => {
    const { item: sections } = JSON.parse(
      readFileSync(join(folder, file), 'utf8'),
    ) as FormDefinition;
    show(sections.flatMap(({ item: items }) => items ?? []));
    expect(screen.queryByText(/cannot show this question/)).toBeNull();
    expect(document.querySelectorAll('[id^=question-]').length).toBeGreaterThan(3);
  });
});
