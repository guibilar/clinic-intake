import { TestPages, textOf } from '../../testing/page';

const STATE = '/api/admin/integrations';
const LIST = '/api/admin/deliveries';

const delivery = (id: string, more: object) => ({
  id,
  responseId: '0193e2a0-1111-7000-8000-0000abcd1234',
  slug: 'skin',
  version: 3,
  status: 'pending',
  attempts: 0,
  createdAt: '2026-01-01T10:00:00Z',
  ...more,
});

const state = (waitingDeliveries: number, failedDeliveries: number, simulatorMode?: string) => ({
  services: [{ name: 'medication-search' }, { name: 'health-record', simulatorMode }],
  waitingDeliveries,
  failedDeliveries,
});

async function open(first: object, items: object[]): Promise<TestPages> {
  const pages = await TestPages.create();
  await pages.open('/admin/integrations');
  await pages.answer('/api/staff/session', { name: 'Kim', role: 'admin' });
  await pages.answer(STATE, first);
  await pages.answer(LIST, { items });
  return pages;
}

const rows = (pages: TestPages) =>
  [...pages.element.querySelectorAll('ul[aria-label=Deliveries] li')].map(textOf);

describe('Integrations', () => {
  it('says what happened to each delivery', async () => {
    const pages = await open(state(0, 2), [
      delivery('1', {}),
      delivery('2', {
        attempts: 2,
        lastErrorCode: 'timeout',
        nextAttemptAt: '2026-01-01T10:01:00Z',
      }),
      delivery('3', { status: 'needs-attention', attempts: 1, lastErrorCode: 'http_422' }),
      delivery('4', {
        status: 'delivered',
        attempts: 1,
        deliveredAt: '2026-01-01T10:00:05Z',
        externalId: 'abc-1',
      }),
      delivery('5', { status: 'lost', lastErrorCode: 'moon' }),
    ]);

    const [waiting, again, failed, delivered, unknown] = rows(pages);
    expect(waiting).toContain('Waiting skin version 3, reference ABCD1234');
    expect(again).toContain('Waiting after attempt 2');
    expect(again).toContain('did not answer in time. Next attempt:');
    expect(failed).toContain('Needs attention after attempt 1');
    expect(failed).toContain('answered with the code 422.');
    expect(failed).toContain('Try again for reference ABCD1234');
    expect(delivered).toContain('ID there: abc-1');
    expect(unknown).toContain('lost');
    expect(unknown).toContain('moon');
    expect(pages.text).toContain('0 waiting, 2 in need of attention');
    // Without a simulator, nobody can play a failure.
    expect(pages.text).not.toContain('This is a demo');
    pages.finish();
  });

  it('tries a delivery again, also when somebody else was faster', async () => {
    const failed = delivery('3', { status: 'needs-attention', attempts: 1 });
    const pages = await open(state(0, 1), [failed]);

    await pages.click('Try again for reference ABCD1234');
    await pages.refuse('/api/admin/deliveries/3/retry', 409, 'delivery_not_failed');

    await pages.answer(STATE, state(0, 0));
    await pages.answer(LIST, { items: [delivery('3', { status: 'delivered', attempts: 1 })] });
    expect(pages.text).toContain('The delivery of ABCD1234 starts again.');
    expect(pages.text).toContain('No delivery waits.');
    expect(rows(pages)[0]).toContain('Delivered');
    pages.finish();
  });

  it('changes the behaviour, and shows the old one after a failure', async () => {
    const pages = await open(state(0, 0, 'normal'), []);
    expect(rows(pages)).toEqual(['Nothing was submitted yet.']);
    const label = [...pages.element.querySelectorAll('label')]
      .map(({ textContent }) => textContent)
      .find((text) => text.includes('Health record'));

    await pages.choose(label ?? '', 'failing');
    const request = await pages.expect('/api/admin/integrations/health-record/simulator-mode');
    expect(request.request.body).toEqual({ mode: 'failing' });
    request.flush({}, { status: 500, statusText: 'x' });
    await pages.settle();
    await pages.answer(STATE, state(0, 0, 'normal'));
    await pages.answer(LIST, { items: [] });

    expect(pages.element.querySelector<HTMLSelectElement>('#health-record')?.value).toBe('normal');
    expect(pages.element.querySelector('app-problem-message')).not.toBeNull();
    pages.finish();
  });

  it('keeps the filter and the open pages after a refresh', async () => {
    const pages = await open(state(0, 0), []);
    await pages.choose('Status', 'delivered');
    await pages.answer(`${LIST}?status=delivered`, { items: [delivery('1', {})], next: 'c1' });
    await pages.click('Show more');
    await pages.answer(`${LIST}?status=delivered&cursor=c1`, { items: [delivery('2', {})] });

    await pages.click('Refresh');
    await pages.answer(STATE, state(0, 0));
    await pages.answer(`${LIST}?status=delivered`, { items: [delivery('1', {})], next: 'c1' });
    await pages.answer(`${LIST}?status=delivered&cursor=c1`, { items: [delivery('2', {})] });

    expect(rows(pages)).toHaveLength(2);
    pages.finish();
  });

  it('looks again by itself only while something waits', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    try {
      const pages = await open(state(1, 0), [delivery('1', {})]);
      vi.advanceTimersByTime(5000);
      await pages.answer(STATE, state(0, 0));
      await pages.answer(LIST, { items: [delivery('1', { status: 'delivered' })] });
      expect(rows(pages)[0]).toContain('Delivered');
      vi.advanceTimersByTime(60_000);
      await pages.settle();
      pages.finish();
    } finally {
      vi.useRealTimers();
    }
  });

  it('goes on after a failed look, and takes the problem away', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    try {
      const pages = await open(state(1, 0), [delivery('1', {})]);
      vi.advanceTimersByTime(5000);
      await pages.refuse(STATE, 503, 'unavailable');
      await pages.answer(LIST, { items: [delivery('1', {})] });
      expect(pages.element.querySelector('app-problem-message')).not.toBeNull();

      vi.advanceTimersByTime(5000);
      await pages.answer(STATE, state(0, 0));
      await pages.answer(LIST, { items: [delivery('1', { status: 'delivered' })] });

      expect(pages.element.querySelector('app-problem-message')).toBeNull();
      expect(pages.text).toContain('No delivery waits.');
      pages.finish();
    } finally {
      vi.useRealTimers();
    }
  });

  it('can show only the deliveries that are on their way', async () => {
    const pages = await open(state(1, 0), [delivery('1', { status: 'sending', attempts: 1 })]);
    await pages.choose('Status', 'sending');
    await pages.answer(`${LIST}?status=sending`, {
      items: [delivery('1', { status: 'sending', attempts: 1 })],
    });
    expect(rows(pages)[0]).toContain('On its way');
    pages.finish();
  });
});
