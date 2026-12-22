import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
  TestRequest,
} from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Answer, FormItem } from '@clinic-intake/form-engine';
import { formOf } from '../../testing/form-of';
import { textOf } from '../../testing/page';
import { FormItemView } from './form-item';
import { FormState } from './form-state';

const SYSTEM = 'http://www.nlm.nih.gov/research/umls/rxnorm';
const result = (code: string, display: string) => ({ system: SYSTEM, code, display });
const aspirin = result('1191', 'aspirin');

describe('LookupQuestion', () => {
  let page: ComponentFixture<FormItemView>;
  let state: FormState;
  let api: HttpTestingController;
  let element: HTMLElement;

  function show(more: Partial<FormItem> = {}, saved: readonly Answer[] = []): void {
    const question: FormItem = {
      linkId: 'q',
      type: 'open-choice',
      text: 'Which medication?',
      extension: [
        { url: 'https://example.org/clinic-intake/fhir/lookup-source', valueCode: 'medications' },
      ],
      ...more,
    };
    const section: FormItem = { linkId: 's', type: 'group', text: 'Section', item: [question] };
    state = new FormState(
      formOf([section]),
      saved.length > 0 ? [{ linkId: 's', item: [{ linkId: 'q', answer: saved }] }] : [],
    );
    page = TestBed.createComponent(FormItemView);
    page.componentRef.setInput('item', question);
    page.componentRef.setInput('state', state);
    element = page.nativeElement as HTMLElement;
    document.body.append(element);
    TestBed.tick();
  }

  const field = () => element.querySelector('input');
  const chosen = () => [...element.querySelectorAll('.chosen li > span')].map(textOf);
  const results = () => [...element.querySelectorAll('.results button')].map(textOf);
  const status = () => textOf(element.querySelector('[role=status]'));

  function type(text: string): void {
    const input = field();
    if (!input) throw new Error('There is no field.');
    input.value = text;
    input.dispatchEvent(new Event('input'));
    TestBed.tick();
  }

  function search(text: string): TestRequest {
    type(text);
    vi.advanceTimersByTime(300);
    TestBed.tick();
    return api.expectOne((request) => request.url === '/api/lookups/medications');
  }

  function answer(request: TestRequest, ...found: object[]): void {
    request.flush({ available: true, results: found });
    TestBed.tick();
  }

  function press(name: string): void {
    const button = [...element.querySelectorAll('button')].find((b) => textOf(b) === name);
    if (!button) throw new Error(`No button "${name}"`);
    button.click();
    TestBed.tick();
  }

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    element.remove();
    api.verify();
    vi.useRealTimers();
  });

  it('adds results and typed names to one list', () => {
    show({ repeats: true });
    const request = search(' asp ');
    expect(request.request.params.get('q')).toBe('asp');
    answer(request, aspirin, result('2', 'aspirin 81 MG Oral Tablet'));
    expect(status()).toBe('2 results');

    press('aspirin');
    expect(chosen()).toEqual(['aspirin']);
    expect(field()?.value).toBe('');
    expect(document.activeElement).toBe(field());
    expect(results()).toEqual([]);

    type('A cream');
    press('Add “A cream” as typed');
    expect(state.answersOf('q')).toEqual([{ valueCoding: aspirin }, { valueString: 'A cream' }]);
    press('Remove aspirin');
    expect(state.answersOf('q')).toEqual([{ valueString: 'A cream' }]);
    expect(status()).toBe('Removed aspirin.');
    vi.runAllTimers();
  });

  it('counts the text in the field, also when nobody adds it', () => {
    show({ repeats: true, required: true }, [{ valueCoding: aspirin }]);
    type('ab');
    expect(state.answersOf('q')).toEqual([{ valueCoding: aspirin }, { valueString: 'ab' }]);
    type('  ');
    expect(state.answersOf('q')).toEqual([{ valueCoding: aspirin }]);
  });

  it('does not make an error of the same answer twice', () => {
    show({ repeats: true }, [{ valueCoding: aspirin }, { valueString: 'Cream' }]);
    type('Cream');
    expect(state.answersOf('q')).toHaveLength(2);
    expect(state.errors().size).toBe(0);
    press('Add “Cream” as typed');
    expect(chosen()).toEqual(['aspirin', 'Cream']);
    answer(search('asp'), aspirin, result('2', 'aspirin 81 MG'));
    expect(results()).toEqual(['aspirin 81 MG']);
    expect(status()).toBe('1 result');
  });

  it('has one answer without repeats', () => {
    show({}, [{ valueString: 'Something' }]);
    expect(field()?.value).toBe('Something');
    answer(search('asp'), aspirin);
    press('aspirin');
    expect(state.answersOf('q')).toEqual([{ valueCoding: aspirin }]);
    expect(field()).toBeNull();
    expect(textOf(document.activeElement)).toBe('Remove aspirin');
    press('Remove aspirin');
    expect(state.answersOf('q')).toEqual([]);
    expect(document.activeElement).toBe(field());
  });

  it('asks once for a word and forgets the search before', () => {
    show({ repeats: true });
    type('asp');
    vi.advanceTimersByTime(200);
    const first = search('aspi');
    const second = search('aspir');
    expect(first.cancelled).toBe(true);
    answer(second, aspirin);
    expect(results()).toEqual(['aspirin']);
    type('as');
    expect(results()).toEqual([]);
    expect(status()).toBe('');
    vi.runAllTimers();
  });

  it.each([
    ['the service', (request: TestRequest) => request.flush({ available: false, results: [] })],
    [
      'the API',
      (request: TestRequest) => request.flush({}, { status: 500, statusText: 'Server Error' }),
    ],
    ['the connection', (request: TestRequest) => request.error(new ProgressEvent('error'))],
  ])('goes on without %s', (_, fail) => {
    show({ repeats: true, required: true });
    fail(search('metformin'));
    TestBed.tick();
    expect(status()).toBe('The search is unavailable. Type the name instead.');
    expect(state.answersOf('q')).toEqual([{ valueString: 'metformin' }]);
    expect(state.errors().size).toBe(0);
    answer(search('metformin 500'), aspirin);
    expect(results()).toEqual(['aspirin']);
  });

  it('says that nothing was found', () => {
    show();
    answer(search('qqq'));
    expect(status()).toBe('No result yet. Type the whole name, or use it as you typed it.');
  });

  it('sends at most 80 characters and never a half one', () => {
    show();
    const request = search(`${'a'.repeat(79)}😀 more`);
    expect(request.request.params.get('q')).toBe('a'.repeat(79));
    answer(request);
  });

  it('uses Enter to add a name, and leaves an empty field alone', () => {
    show({ repeats: true });
    const enter = () => {
      const event = new KeyboardEvent('keydown', { key: 'Enter', cancelable: true });
      field()?.dispatchEvent(event);
      TestBed.tick();
      return event.defaultPrevented;
    };
    expect(enter()).toBe(false);
    type('Cream');
    expect(enter()).toBe(true);
    expect(chosen()).toEqual(['Cream']);

    // This Enter only ends a word of an input method, for example for Japanese.
    type('アスピ');
    field()?.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', isComposing: true }));
    TestBed.tick();
    expect(chosen()).toEqual(['Cream']);
  });

  it('shows the error of the typed text', () => {
    show({ maxLength: 5, repeats: true });
    type('123456');
    field()?.dispatchEvent(new Event('blur'));
    TestBed.tick();
    expect(textOf(element.querySelector('.error'))).toBe('Use 5 characters or fewer.');
    expect(field()?.getAttribute('aria-describedby')).toBe('question-q-error question-q-hint');
  });

  it('stops the search when it disappears', () => {
    show();
    const request = search('asp');
    page.destroy();
    expect(request.cancelled).toBe(true);
  });
});
