import { TestPages, textOf } from '../../testing/page';

describe('Audit', () => {
  it('says who did what, also for an action that this page does not know', async () => {
    const pages = await TestPages.create();
    const entry = (action: string, staffName?: string) => ({
      id: action,
      occurredAt: '2026-01-01T10:00:00Z',
      action,
      staffName,
      targetId: '0193e2a0-1111-7000-8000-0000abcd1234',
      slug: 'skin',
      version: 3,
    });
    await pages.open('/admin/audit');
    await pages.answer('/api/staff/session', { name: 'Kim', role: 'admin' });
    await pages.answer('/api/admin/audit', {
      items: [
        entry('form.published', 'Kim'),
        entry('response.submitted'),
        entry('delivery.retried', 'Kim'),
      ],
      next: 'c1',
    });
    await pages.click('Show more');
    await pages.answer('/api/admin/audit?cursor=c1', { items: [entry('form.sold', 'Robin')] });

    const rows = [...pages.element.querySelectorAll('li')].map(textOf);
    expect(rows[0]).toContain('Kim published a form skin version 3');
    expect(rows[1]).toContain('A patient submitted a form skin version 3, reference ABCD1234');
    expect(rows[2]).toContain('to the health record again skin version 3, reference ABCD1234');
    expect(rows[3]).toContain('Robin form.sold');
    expect(pages.element.querySelectorAll('li a')).toHaveLength(2);
    pages.finish();
  });
});
