import { HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from '../app';
import { toApiProblem } from '../core/api-problem';
import { ProblemMessage } from '../core/problem-message';
import { StaffSession } from '../staff/staff-session';
import { Visitor, watchForEnd } from './visitor';

const EXPIRES = '2026-05-02T10:00:00Z';

async function open() {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([watchForEnd])),
      provideHttpClientTesting(),
    ],
  });
  const fixture = TestBed.createComponent(App);
  const api = TestBed.inject(HttpTestingController);
  const page = fixture.nativeElement as HTMLElement;
  await fixture.whenStable();
  const settle = async () => {
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();
  };
  const start = () => {
    [...page.querySelectorAll('button')].find((b) => b.textContent === 'Start the demo')?.click();
  };
  return { api, page, settle, start };
}

describe('the public demo', () => {
  it('asks a visitor without a clinic to start one, and creates nothing before that', async () => {
    const { api, page, settle, start } = await open();
    api.expectOne('/api/workspace').flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    expect(page.querySelector('router-outlet')).toBeNull();
    api.verify();

    start();
    start();
    const workspace = { name: 'Harbor Clinic', expiresAt: EXPIRES };
    api.expectOne('/api/demo/workspace').flush(workspace);
    await settle();
    api.expectOne('/api/workspace').flush(workspace);
    await settle();
    expect(page.querySelector('router-outlet')).not.toBeNull();
    expect(page.querySelector('app-guide')).not.toBeNull();
    expect(page.querySelector('[aria-current]')?.textContent).toBe('Patient');
  });

  it('explains a browser that refuses the cookie', async () => {
    const { api, page, settle, start } = await open();
    const nobody = { status: 204, statusText: 'No Content' };
    api.expectOne('/api/workspace').flush(null, nobody);
    await settle();
    start();
    api.expectOne('/api/demo/workspace').flush({ name: 'Harbor Clinic', expiresAt: EXPIRES });
    await settle();
    api.expectOne('/api/workspace').flush(null, nobody);
    await settle();
    expect(page.querySelector('[role=alert]')?.textContent).toContain('allow cookies');
    expect(page.querySelector('router-outlet')).toBeNull();
  });

  it.each([
    ['demo_full', 503, 'All demo clinics are in use'],
    ['too_many_workspaces', 429, 'Your network started many'],
  ])('explains the refusal %s', async (code, status, text) => {
    const { api, page, settle, start } = await open();
    api.expectOne('/api/workspace').flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    start();
    api.expectOne('/api/demo/workspace').flush({ code }, { status, statusText: 'Refused' });
    await settle();
    expect(page.querySelector('[role=alert]')?.textContent).toContain(text);
  });

  it('shows no roles and no guide in a clinic that everybody shares', async () => {
    const { api, page, settle } = await open();
    api.expectOne('/api/workspace').flush({ name: 'Harbor Clinic' });
    await settle();
    expect(page.querySelector('router-outlet')).not.toBeNull();
    expect(page.querySelector('app-guide')).toBeNull();
    expect(page.querySelector('nav')?.textContent).toContain('Staff');
  });

  it('lets each page say what is wrong when the API does not answer', async () => {
    const { api, page, settle } = await open();
    api.expectOne('/api/workspace').flush(null, { status: 502, statusText: 'Bad Gateway' });
    await settle();
    expect(page.querySelector('router-outlet')).not.toBeNull();

    // The API works again, and the page finds out that this visitor has no clinic yet.
    void TestBed.inject(Visitor).load();
    api.expectOne('/api/workspace').flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    expect(page.querySelector('router-outlet')).toBeNull();
    expect(page.querySelector('app-start')).not.toBeNull();
  });

  it('keeps the new role when an older question about it is answered later', async () => {
    const { api, settle } = await open();
    const visitor = TestBed.inject(Visitor);
    api.expectOne('/api/workspace').flush({ name: 'Harbor Clinic', expiresAt: EXPIRES });
    await settle();
    const question = api.expectOne('/api/staff/session');
    const change = visitor.switchTo('admin');
    api.expectOne('/api/demo/staff-session').flush({ name: 'Demo admin', role: 'admin' });
    await change;
    question.flush(null, { status: 204, statusText: 'No Content' });
    await settle();
    expect(TestBed.inject(StaffSession).role()).toBe('admin');
  });

  it('says what a visitor can do when their clinic is full', () => {
    const fixture = TestBed.createComponent(ProblemMessage);
    const body = { code: 'workspace_full', traceId: 'abc' };
    fixture.componentRef.setInput(
      'problem',
      toApiProblem(new HttpErrorResponse({ status: 409, error: body })),
    );
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent;
    expect(text).toContain('Your demo clinic is full');
    expect(text).not.toContain('Error ID');
  });
});
