import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormItem } from '@clinic-intake/form-engine';
import { formOf } from '../../testing/form-of';
import { FormItemView } from './form-item';
import { FormState } from './form-state';

describe('FormItemView', () => {
  let page: ComponentFixture<FormItemView>;
  let state: FormState;
  let element: HTMLElement;

  function show(type: string, more: Partial<FormItem> = {}): void {
    const question: FormItem = {
      linkId: 'q',
      type: type as FormItem['type'],
      text: 'Ask',
      ...more,
    };
    const section: FormItem = { linkId: 's', type: 'group', text: 'Section', item: [question] };
    state = new FormState(formOf([section]), []);
    page = TestBed.createComponent(FormItemView);
    page.componentRef.setInput('item', question);
    page.componentRef.setInput('state', state);
    TestBed.tick();
    element = page.nativeElement as HTMLElement;
  }

  function type(text: string): void {
    const field = element.querySelector<HTMLInputElement>('input, textarea');
    if (!field) throw new Error('There is no field.');
    field.value = text;
    field.dispatchEvent(new Event('input'));
    TestBed.tick();
  }

  const options = () => [...element.querySelectorAll('input')];
  const click = (index: number) => {
    options()[index]?.click();
    TestBed.tick();
  };

  it.each([
    ['string', 'Ana', { valueString: 'Ana' }],
    ['text', 'Two\nlines', { valueString: 'Two\nlines' }],
    ['integer', ' 12 ', { valueInteger: 12 }],
    ['decimal', '4,50', { valueDecimal: 4.5 }],
    ['date', '2020-02-29', { valueDate: '2020-02-29' }],
  ])('reads a %s', (kind, text, answer) => {
    show(kind);
    expect(element.querySelector('label')?.control).toBe(element.querySelector('input, textarea'));
    type(text);
    expect(state.answersOf('q')).toEqual([answer]);
    type('');
    expect(state.answersOf('q')).toEqual([]);
  });

  it('keeps the text as typed', () => {
    show('decimal');
    type('4,50');
    expect(options()[0]?.value).toBe('4,50');
  });

  it.each(['ten', '1.5', '1e3', '٣'])('does not read %s as a whole number', (text) => {
    show('integer');
    type(text);
    expect(state.answersOf('q')).toEqual([]);
    options()[0]?.dispatchEvent(new Event('blur'));
    TestBed.tick();
    expect(element.textContent).toContain('Enter a whole number');
    expect(options()[0]?.getAttribute('aria-describedby')).toBe('question-q-error');
  });

  it('shows an error only after the click that left the field', async () => {
    show('integer');
    type('ten');
    document.dispatchEvent(new MouseEvent('mousedown'));
    options()[0]?.dispatchEvent(new Event('blur'));
    TestBed.tick();
    expect(element.querySelector('.error')).toBeNull();
    document.dispatchEvent(new MouseEvent('mouseup'));
    await new Promise((done) => setTimeout(done));
    TestBed.tick();
    expect(element.querySelector('.error')).not.toBeNull();
  });

  it('shows the unreadable text again after a return to the step', () => {
    show('integer');
    type('ten');
    const again = TestBed.createComponent(FormItemView);
    again.componentRef.setInput('item', state.definition.item[0]?.item?.[0]);
    again.componentRef.setInput('state', state);
    TestBed.tick();
    expect((again.nativeElement as HTMLElement).querySelector('input')?.value).toBe('ten');
  });

  it('forgets an incomplete date after a return to the step', () => {
    show('date');
    state.setUnreadableText('q', '');
    const again = TestBed.createComponent(FormItemView);
    again.componentRef.setInput('item', state.definition.item[0]?.item?.[0]);
    again.componentRef.setInput('state', state);
    TestBed.tick();
    expect(state.errors().has('q')).toBe(false);
  });

  it('reads yes and no, and clears an optional answer', () => {
    show('boolean');
    click(1);
    expect(state.answersOf('q')).toEqual([{ valueBoolean: false }]);
    element.querySelector('button')?.click();
    TestBed.tick();
    expect(state.answersOf('q')).toEqual([]);
    expect(options().some((option) => option.checked)).toBe(false);
  });

  it('replaces a single choice, and keeps the system of its code', () => {
    show('choice', {
      answerOption: ['one', 'two'].map((system) => ({
        valueCoding: { system, code: 'a', display: system },
      })),
    });
    click(0);
    click(1);
    expect(state.answersOf('q')).toEqual([{ valueCoding: { system: 'two', code: 'a' } }]);
    expect(options().map((option) => option.checked)).toEqual([false, true]);
  });

  it('removes a character that the API refuses', () => {
    show('string');
    type('a\0b');
    expect(state.answersOf('q')).toEqual([{ valueString: 'ab' }]);
  });

  it('gives several options in the order of the form', () => {
    show('choice', {
      repeats: true,
      answerOption: ['a', 'b', 'c'].map((code) => ({ valueCoding: { code, display: code } })),
    });
    click(2);
    click(0);
    expect(state.answersOf('q')).toEqual([
      { valueCoding: { code: 'a' } },
      { valueCoding: { code: 'c' } },
    ]);
    click(2);
    expect(state.answersOf('q')).toEqual([{ valueCoding: { code: 'a' } }]);
  });

  it('shows a clear message for an unknown type', () => {
    show('attachment');
    expect(element.textContent).toContain('Ask');
    expect(element.textContent).toContain('cannot show this question');
  });
});
