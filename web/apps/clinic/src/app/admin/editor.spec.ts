import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Editor } from './editor';
import { StaffSession } from '../staff/staff-session';

const PATH = '/api/admin/forms/f1';

describe('Editor', () => {
  let page: ComponentFixture<Editor>;
  let api: HttpTestingController;
  let session: StaffSession;

  const element = () => page.nativeElement as HTMLElement;
  const field = <T extends Element>(selector: string) => element().querySelector(selector) as T;
  const settle = async () => {
    TestBed.tick();
    await new Promise((done) => setTimeout(done));
    TestBed.tick();
  };
  const click = async (name: string) => {
    [...element().querySelectorAll('button')]
      .find((button) => button.textContent.trim() === name)
      ?.click();
    await settle();
  };
  const type = (selector: string, text: string) => {
    const input = field<HTMLInputElement>(selector);
    input.value = text;
    input.dispatchEvent(new Event('input'));
    TestBed.tick();
  };
  const answer = async (request: TestRequest, body: object | null, revision?: string) => {
    request.flush(body, revision ? { headers: { ETag: revision } } : {});
    await settle();
  };
  const published = { title: 'Eyes', item: [] as object[] };
  const load = async (items: object[] = []) => {
    await answer(api.expectOne(`${PATH}/versions`), [
      { id: 'v1', number: 1, publishedAt: '2026-01-01T00:00:00Z', active: true },
    ]);
    await answer(api.expectOne(`${PATH}/versions/1`), published);
    await answer(api.expectOne('/api/admin/sections'), [
      { id: 's1', slug: 'medications', title: 'Medications', latestVersion: 2 },
    ]);
    await answer(api.expectOne(`${PATH}/draft`), { title: 'Eyes', item: items }, '"1"');
  };
  const loadAsJson = async () => {
    await load();
    await click('JSON');
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(HttpTestingController);
    session = TestBed.inject(StaffSession);
    session.staff.set({ name: 'A', role: 'admin' });
    page = TestBed.createComponent(Editor);
    page.componentRef.setInput('kind', 'forms');
    page.componentRef.setInput('id', 'f1');
    await settle();
  });

  afterEach(() => {
    api.verify();
  });

  it('gives the text of one form to no other form that opens during the save', async () => {
    await load();
    type('#title', 'Ears');
    await click('Save draft');
    const save = api.expectOne({ method: 'PUT', url: `${PATH}/draft` });
    page.componentRef.setInput('id', 'f2');
    await settle();
    await answer(api.expectOne('/api/admin/forms/f2/versions'), []);
    await answer(api.expectOne('/api/admin/forms/f2/draft'), { title: 'Nose', item: [] }, '"9"');
    await answer(save, null, '"2"');
    expect(field<HTMLInputElement>('#title').value).toBe('Nose');
    expect(element().textContent).not.toContain('Not saved');
    expect(element().textContent).not.toContain('The draft is saved');
  });

  it('saves the changes before it publishes them', async () => {
    await loadAsJson();
    type('#items', '[{"linkId":"s"}]');
    await click('Publish');
    const save = api.expectOne(`${PATH}/draft`);
    expect(save.request.body).toEqual({ title: 'Eyes', item: [{ linkId: 's' }] });
    expect(save.request.headers.get('If-Match')).toBe('"1"');
    await answer(save, null, '"2"');
    const publish = api.expectOne(`${PATH}/versions`);
    expect(publish.request.headers.get('If-Match')).toBe('"2"');
    await answer(publish, { id: 'v2', number: 2 });
    await answer(api.expectOne(`${PATH}/versions`), []);
    expect(field('[role=status]').textContent).toContain('Version 2 is active');
  });

  it('keeps what the admin types during a save', async () => {
    await load();
    type('#title', 'One');
    await click('Save draft');
    type('#title', 'One two');
    await answer(api.expectOne(`${PATH}/draft`), null, '"2"');
    expect(field<HTMLInputElement>('#title').value).toBe('One two');
    expect(field('[role=status]').textContent).toContain('without your last changes');
    await click('Save draft');
    const second = api.expectOne(`${PATH}/draft`);
    expect(second.request.headers.get('If-Match')).toBe('"2"');
    await answer(second, null, '"3"');
  });

  it('sends nothing when the text is not correct JSON', async () => {
    await loadAsJson();
    type('#items', '[');
    await click('Save draft');
    expect(field('[role=alert]').textContent).toContain('not correct JSON');
  });

  it('shows each problem at its item', async () => {
    await load();
    await click('Check');
    await answer(api.expectOne(`${PATH}/draft/validate`), {
      errors: [{ code: 'item.empty_section', linkId: 'eyes' }],
    });
    expect(field('[role=alert]').textContent).toMatch(/eyes\s*:\s*This section has no items/);
  });

  it('shows only the content of the form that a link opened in the same editor', async () => {
    await load();
    await click('Check');
    await answer(api.expectOne(`${PATH}/draft/validate`), { errors: [] });
    expect(element().textContent).toContain('Version 1');
    page.componentRef.setInput('id', 'f2');
    await settle();
    expect(element().textContent).not.toContain('Version 1');
    expect(element().textContent).not.toContain('no problems');
    const other = PATH.replace('f1', 'f2');
    await answer(api.expectOne(`${other}/versions`), []);
    await answer(api.expectOne(`${other}/draft`), { title: 'Ears', item: [] }, '"7"');
    expect(field('h1').textContent).toBe('Ears');
  });

  it('loads after a new sign-in when the session had ended', async () => {
    for (const path of [`${PATH}/versions`, `${PATH}/draft`, '/api/admin/sections']) {
      api.expectOne(path).flush(null, { status: 401, statusText: 'Unauthorized' });
      await settle();
    }
    session.staff.set({ name: 'A', role: 'admin' });
    await settle();
    await load();
    expect(field<HTMLInputElement>('#title').value).toBe('Eyes');
  });
});
