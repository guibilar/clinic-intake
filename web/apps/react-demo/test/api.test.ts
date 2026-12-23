import { FormDefinition, ResponseItem } from '@clinic-intake/form-engine';
import { afterEach, expect, it, vi } from 'vitest';
import { OpenForm, Sender } from '../src/api';

const answer = (text: string): ResponseItem[] => [
  { linkId: 'reason', answer: [{ valueString: text }] },
];
const open = {
  response: { id: 'mine', formVersionId: 'v1', answers: [] },
  definition: {} as FormDefinition,
  revision: '"1"',
} as unknown as OpenForm;

/** An API with one stored response. Each string in `lost` drops the reply to the next request of that kind. */
function fakeApi(lost: ('save' | 'submit')[] = [], neverArrives: number[] = []) {
  const stored = {
    id: 'mine',
    revision: 1,
    answers: [] as readonly ResponseItem[],
    submittedAt: null as string | null,
  };
  let saves = 0;
  vi.stubGlobal('fetch', (path: string, init: RequestInit = {}) => {
    const etag = () => `"${String(stored.revision)}"`;
    if (path.endsWith('/current')) {
      return Promise.resolve(Response.json(stored, { headers: { ETag: etag() } }));
    }
    const kind = path.endsWith('/submit') ? 'submit' : 'save';
    if (kind === 'save' && neverArrives.includes(++saves)) return Promise.reject(new TypeError());
    if (stored.submittedAt) return Promise.resolve(new Response('{}', { status: 409 }));
    if ((init.headers as Record<string, string>)['If-Match'] !== etag()) {
      return Promise.resolve(new Response('{}', { status: 412 }));
    }
    stored.revision++;
    if (kind === 'submit') stored.submittedAt = 'now';
    else {
      stored.answers = (JSON.parse(init.body as string) as { answers: ResponseItem[] }).answers;
    }
    if (lost[0] === kind) {
      lost.shift();
      return Promise.reject(new TypeError());
    }
    return Promise.resolve(new Response(null, { status: 204, headers: { ETag: etag() } }));
  });
  return stored;
}

afterEach(() => {
  vi.unstubAllGlobals();
});

it('sends changed answers after two failures, the first one stored and the second one not', async () => {
  const stored = fakeApi(['save'], [2]);
  const sender = new Sender(open);
  await expect(sender.send(answer('one'))).rejects.toMatchObject({ status: 0 });
  await expect(sender.send(answer('two'))).rejects.toMatchObject({ status: 0 });
  await sender.send(answer('three'));
  expect(stored).toMatchObject({ answers: answer('three'), submittedAt: 'now' });
});

it('knows its own submission when only the reply got lost', async () => {
  fakeApi(['submit']);
  const sender = new Sender(open);
  await expect(sender.send(answer('one'))).rejects.toMatchObject({ status: 0 });
  await sender.send(answer('one'));
});

it('never replaces the answers of another window', async () => {
  const stored = fakeApi();
  Object.assign(stored, { revision: 5, answers: answer('from another window') });
  await expect(new Sender(open).send(answer('mine'))).rejects.toMatchObject({ status: 412 });
  Object.assign(stored, { submittedAt: 'now' });
  await expect(new Sender(open).send(answer('mine'))).rejects.toMatchObject({ status: 412 });
  expect(stored.answers).toEqual(answer('from another window'));
});
