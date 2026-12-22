import { TestPages } from '../../testing/page';

const SESSION = '/api/staff/session';
const CLINICIAN = { name: 'Demo clinician', role: 'clinician' };
const ADMIN = { name: 'Demo admin', role: 'admin' };
const LIST = '/api/clinic/responses';

describe('StaffArea', () => {
  let pages: TestPages;

  beforeEach(async () => {
    pages = await TestPages.create();
  });

  afterEach(() => {
    pages.finish();
  });

  const showList = async () => {
    await pages.answer('/api/forms', []);
    await pages.answer(LIST, { items: [] });
  };

  it.each([
    ['/admin', CLINICIAN, '/clinic'],
    ['/clinic', ADMIN, '/admin'],
  ])('brings somebody who opens %s to the pages of the own role', async (url, staff, home) => {
    await pages.open(url);
    await pages.answer(SESSION, staff);
    for (let turn = 0; pages.url !== home && turn < 50; turn++) await pages.settle();
    expect(pages.url).toBe(home);
    if (home === '/clinic') await showList();
    else {
      await pages.answer('/api/admin/forms', []);
      await pages.answer('/api/admin/sections', []);
    }
    expect(pages.text).not.toContain('no access');
  });

  it('refuses an address of another role, asks for no answers, and shows the way back', async () => {
    await pages.open('/clinic/responses/r1');
    await pages.answer(SESSION, ADMIN);
    expect(pages.text).toContain('You have no access to this page');
    expect(pages.text).toContain('Your pages start at Forms and sections.');
    pages.api.expectNone(`${LIST}/r1`);
  });

  it('removes the answers of patients from the screen when the session ends', async () => {
    await pages.open('/clinic');
    await pages.answer(SESSION, CLINICIAN);
    await pages.answer('/api/forms', []);
    const row = {
      id: 'r1',
      formTitle: 'Eyes',
      formVersion: 1,
      submittedAt: '2026-01-01T00:00:00Z',
      importantFlags: 0,
      otherFlags: 0,
    };
    await pages.answer(LIST, { items: [row], next: 'c1' });
    expect(pages.text).toContain('Eyes');

    await pages.click('Show more');
    await pages.refuse(`${LIST}?cursor=c1`, 401);

    expect(pages.text).toContain('Your session ended. Sign in again to continue.');
    expect(pages.text).not.toContain('Your changes are still here');
    expect(pages.text).not.toContain('Eyes');
  });

  it('does not say that a session ended after a sign-out', async () => {
    await pages.open('/clinic');
    await pages.answer(SESSION, CLINICIAN);
    await showList();
    await pages.click('Sign out');
    await pages.answer(SESSION, null);
    expect(pages.text).toContain('Sign in');
    expect(pages.text).not.toContain('Your session ended');
  });
});
