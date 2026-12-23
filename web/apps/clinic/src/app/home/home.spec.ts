import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Visitor } from '../demo/visitor';
import { Home } from './home';

describe('Home', () => {
  let page: ComponentFixture<Home>;
  let api: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(HttpTestingController);
    page = TestBed.createComponent(Home);
    document.body.append(page.nativeElement as HTMLElement);
    TestBed.tick();
  });

  const element = () => page.nativeElement as HTMLElement;
  const answer = async (current: object | null) => {
    api.expectOne('/api/forms').flush([{ id: 'f1', title: 'Cardiology intake' }]);
    api.expectOne('/api/responses/current').flush(current);
    await page.whenStable();
  };

  it('shows the clinic and its forms', async () => {
    await answer(null);
    TestBed.inject(Visitor).workspace.set({ name: 'Harbor Clinic' });
    TestBed.tick();
    expect(element().querySelector('h1')?.textContent).toContain('Harbor Clinic');
    expect(element().querySelector('button')?.textContent).toContain('Cardiology intake');
    expect(element().textContent).not.toContain('Continue');
  });

  it('offers to continue a form that is not submitted', async () => {
    await answer({ formTitle: 'Dermatology intake' });
    expect(element().querySelector('a')?.textContent).toContain('Continue');
    expect(element().textContent).toContain('cannot open your saved answers');
  });

  it('shows the error ID, and loads again on request', async () => {
    api.expectOne('/api/responses/current').flush(null);
    api
      .expectOne('/api/forms')
      .flush({ traceId: 'abc123' }, { status: 500, statusText: 'Internal Server Error' });
    await page.whenStable();
    expect(element().textContent).toContain('abc123');

    const button = element().querySelector('button');
    button?.focus();
    button?.click();
    TestBed.tick();
    expect(element().textContent).toContain('Loading');
    expect(element().textContent).not.toContain('abc123');
    expect(document.activeElement).toBe(button);
    api.expectOne('/api/workspace').flush({ name: 'Harbor Clinic' });
    await answer(null);
    expect(element().textContent).toContain('Cardiology intake');
    expect(document.activeElement?.tagName).toBe('H1');
  });
});
