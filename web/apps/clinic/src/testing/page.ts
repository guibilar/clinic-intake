import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app/app.routes';

/** The text as somebody reads it: with a space between two elements, but not before a full stop or a comma. */
export function textOf(element: Element | null): string {
  if (!element) return '';
  const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT);
  const texts: string[] = [];
  while (walker.nextNode()) texts.push(walker.currentNode.textContent ?? '');
  return texts
    .join(' ')
    .replace(/\s+/g, ' ')
    .replace(/ (?=[.,])/g, '')
    .trim();
}

/** The real routes with a fake API, for tests that go through several pages. */
export class TestPages {
  private constructor(
    private readonly harness: RouterTestingHarness,
    readonly api: HttpTestingController,
  ) {}

  static async create(): Promise<TestPages> {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes, withComponentInputBinding()),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    const harness = await RouterTestingHarness.create();
    document.body.append(harness.fixture.nativeElement as HTMLElement);
    return new TestPages(harness, TestBed.inject(HttpTestingController));
  }

  get element(): HTMLElement {
    return this.harness.fixture.nativeElement as HTMLElement;
  }

  get text(): string {
    return textOf(this.element);
  }

  get url(): string {
    return TestBed.inject(Router).url;
  }

  async open(url: string): Promise<void> {
    await this.harness.navigateByUrl(url);
    await this.settle();
  }

  async settle(): Promise<void> {
    for (let turn = 0; turn < 3; turn++) {
      TestBed.tick();
      await new Promise((done) => setTimeout(done));
    }
  }

  /** Waits for the request, because a page can load its code first. */
  async expect(url: string): Promise<TestRequest> {
    for (let turn = 0; turn < 50; turn++) {
      const [found] = this.api.match(({ urlWithParams }) => urlWithParams === url);
      if (found) return found;
      await this.settle();
    }
    throw new Error(`No request for ${url}`);
  }

  async answer(url: string, body: object | null): Promise<void> {
    (await this.expect(url)).flush(body);
    await this.settle();
  }

  async refuse(url: string, status: number, code = 'x'): Promise<void> {
    (await this.expect(url)).flush({ code, traceId: 'trace-1' }, { status, statusText: code });
    await this.settle();
  }

  async click(name: string): Promise<void> {
    const found = [...this.element.querySelectorAll<HTMLElement>('button, a')].find(
      (control) => control.textContent.replace(/\s+/g, ' ').trim() === name,
    );
    if (!found) throw new Error(`No control "${name}"`);
    found.click();
    await this.settle();
  }

  async choose(label: string, value: string): Promise<void> {
    const found = [...this.element.querySelectorAll('label')].find(
      ({ textContent }) => textContent === label,
    );
    const field = found?.control as HTMLInputElement | HTMLSelectElement;
    field.value = value;
    field.dispatchEvent(new Event('change'));
    await this.settle();
  }

  finish(): void {
    this.element.remove();
    this.api.verify();
  }
}
