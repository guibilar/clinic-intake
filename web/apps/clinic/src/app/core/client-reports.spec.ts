import { Component, ErrorHandler } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { ClientReport } from '@clinic-intake/api-client';
import { ClientReports, ReportingErrorHandler } from './client-reports';

@Component({ template: '' })
class Page {}

describe('ClientReports', () => {
  let request: ReturnType<typeof vi.fn<(url: string, init: RequestInit) => Promise<Response>>>;
  let reports: ClientReports;
  const sent = () =>
    request.mock.calls.map(([, init]) => JSON.parse(init.body as string) as ClientReport);

  beforeEach(async () => {
    vi.useFakeTimers();
    request = vi.fn(() => Promise.resolve(new Response(null, { status: 204 })));
    vi.stubGlobal('fetch', request);
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'intake/:step', component: Page }]),
        { provide: ErrorHandler, useClass: ReportingErrorHandler },
      ],
    });
    reports = TestBed.inject(ClientReports);
    await TestBed.inject(Router).navigateByUrl('/intake/3?name=Kim');
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('sends codes and the template of the address, but no text of an error', async () => {
    vi.spyOn(console, 'error').mockReturnValue();
    TestBed.inject(ErrorHandler).handleError(new Error('Kim has a headache'));
    reports.saveFailed('0af7651916cd43dd8448eb211c80319c');
    reports.unknownType('attachment');
    reports.unknownType('attachment');
    reports.unknownType('Not a type');
    await vi.advanceTimersByTimeAsync(1000);

    expect(sent()).toEqual([
      {
        version: 'development',
        route: '/intake/:step',
        errors: [
          { code: 'uncaught' },
          { code: 'save_failed', traceId: '0af7651916cd43dd8448eb211c80319c' },
          { code: 'unknown_type', componentType: 'attachment' },
          { code: 'unknown_type' },
        ],
        vitals: [],
      },
    ]);
  });

  it('stops after 20 errors', async () => {
    for (let i = 0; i < 50; i++) reports.uncaught();
    await vi.advanceTimersByTimeAsync(1000);
    reports.uncaught();
    await vi.advanceTimersByTimeAsync(1000);
    expect(sent().flatMap(({ errors }) => errors)).toHaveLength(20);
  });

  it('sends again when the connection is back', async () => {
    request.mockRejectedValueOnce(new TypeError('no network'));
    reports.saveFailed(null);
    await vi.advanceTimersByTimeAsync(1000);
    window.dispatchEvent(new Event('online'));
    expect(sent().map(({ errors }) => errors)).toEqual([
      [{ code: 'save_failed' }],
      [{ code: 'save_failed' }],
    ]);
  });

  it('keeps measurements until the patient leaves the page', () => {
    reports.vital({ name: 'LCP', value: 900 }, '/');
    expect(request).not.toHaveBeenCalled();
    vi.spyOn(document, 'visibilityState', 'get').mockReturnValue('hidden');
    document.dispatchEvent(new Event('visibilitychange'));
    expect(sent()).toMatchObject([{ route: '/', vitals: [{ name: 'LCP', value: 900 }] }]);
  });
});
