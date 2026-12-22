import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Home } from './home';

describe('Home', () => {
  let page: ComponentFixture<Home>;
  let api: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(HttpTestingController);
    page = TestBed.createComponent(Home);
    TestBed.tick();
  });

  const text = () => (page.nativeElement as HTMLElement).textContent;

  it('shows the workspace name', async () => {
    api.expectOne('/api/workspace').flush({ name: 'Harbor Clinic' });
    await page.whenStable();
    expect(text()).toContain('Harbor Clinic');
  });

  it('shows the error ID, and loads again on request', async () => {
    api
      .expectOne('/api/workspace')
      .flush({ traceId: 'abc123' }, { status: 500, statusText: 'Internal Server Error' });
    await page.whenStable();
    expect(text()).toContain('abc123');

    (page.nativeElement as HTMLElement).querySelector('button')?.click();
    TestBed.tick();
    api.expectOne('/api/workspace').flush({ name: 'Harbor Clinic' });
    await page.whenStable();
    expect(text()).toContain('Harbor Clinic');
    expect(text()).not.toContain('abc123');
  });
});
