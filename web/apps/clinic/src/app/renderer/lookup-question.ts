import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  input,
  linkedSignal,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { LookupResult } from '@clinic-intake/api-client';
import { Answer, FormItem } from '@clinic-intake/form-engine';
import { Subscription, switchMap, timer } from 'rxjs';
import { errorText } from './error-text';
import { FormState } from './form-state';
import { LookupApi } from './lookup-api';
import { MousePress } from './mouse-press';
import { answerText } from './options';

const MIN_LENGTH = 3;
const MAX_LENGTH = 80;
/** Short enough to feel direct, and long enough for one request per word and not per letter. */
const PAUSE = 300;
const UNAVAILABLE = 'The search is unavailable. Type the name instead.';

/**
 * A question with a search in another system. The typed text always counts as an answer, so the search can fail or find
 * nothing and the patient still goes on.
 */
@Component({
  selector: 'app-lookup-question',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './question.css',
  template: `
    <label class="label" [for]="id()">
      {{ item().text }}
      @if (!item().required) {
        <span class="optional">(optional)</span>
      }
    </label>
    @if (error(); as error) {
      <p class="error" [id]="id() + '-error'">{{ error }}</p>
    }
    @if (chosen().length > 0) {
      <ul class="chosen" [attr.aria-label]="'Your answers to: ' + item().text">
        @for (answer of chosen(); track $index) {
          <li>
            <span>{{ nameOf(answer) }}</span>
            <button type="button" class="clear" (click)="remove($index)">
              Remove<span class="visually-hidden"> {{ nameOf(answer) }}</span>
            </button>
          </li>
        }
      </ul>
    }
    @if (hasField()) {
      <p class="hint" [id]="id() + '-hint'">
        {{ item().repeats ? 'Add one after the other. ' : '' }}Type the whole name to search. A
        public service gets this text, but not who you are.
      </p>
      <input
        #field
        type="text"
        autocomplete="off"
        autocapitalize="none"
        spellcheck="false"
        [id]="id()"
        [value]="text()"
        [attr.aria-required]="(item().required && chosen().length === 0) || null"
        [attr.aria-invalid]="!!error()"
        [attr.aria-describedby]="(error() ? id() + '-error ' : '') + id() + '-hint'"
        (input)="read(field.value)"
        (blur)="leave()"
        (keydown.enter)="enter($event)"
      />
    }
    <p class="hint" role="status">{{ status() }}</p>
    @if (results().length > 0) {
      <ul class="results" aria-label="Search results">
        @for (result of results(); track result.code) {
          <li>
            <button type="button" class="option" (click)="choose(result)">
              {{ result.display }}
            </button>
          </li>
        }
      </ul>
    }
    @if (item().repeats && text().trim() !== '') {
      <button type="button" class="secondary" (click)="addAsTyped()">
        Add “{{ text().trim() }}” as typed
      </button>
    }
  `,
})
export class LookupQuestion {
  readonly item = input.required<FormItem>();
  readonly state = input.required<FormState>();
  private readonly api = inject(LookupApi);
  private readonly mouse = inject(MousePress);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly field = viewChild<ElementRef<HTMLInputElement>>('field');

  protected readonly id = computed(() => `question-${this.item().linkId}`);
  protected readonly error = computed(() => {
    const error = this.state().visibleError(this.item().linkId);
    return error && errorText(error, this.item());
  });

  private readonly source = computed(() => ({ item: this.item(), state: this.state() }));
  /** The answers in the list. A single answer that is only text stays in the field. */
  protected readonly chosen = linkedSignal<readonly Answer[]>(() => {
    const { item, state } = this.source();
    const saved = untracked(() => state.answersOf(item.linkId));
    return item.repeats ? saved : saved.filter((answer) => answer.valueCoding);
  });
  /** The text in the field. It is an answer too, although the patient did not add it to the list. */
  protected readonly text = linkedSignal(() => {
    const { item, state } = this.source();
    return item.repeats
      ? ''
      : (untracked(() => state.answersOf(item.linkId)[0]?.valueString) ?? '');
  });
  protected readonly hasField = computed(
    () => this.item().repeats === true || this.chosen().length === 0,
  );

  private readonly found = signal<readonly LookupResult[]>([]);
  protected readonly status = signal('');
  protected readonly results = computed(() => {
    const codes = new Set(this.chosen().map((answer) => answer.valueCoding?.code));
    return this.found().filter(({ code }) => !codes.has(code));
  });
  private search?: Subscription;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.search?.unsubscribe());
  }

  protected nameOf(answer: Answer): string {
    return answerText(this.item(), [answer]);
  }

  protected read(text: string): void {
    // The API refuses this character, which only a paste can contain.
    this.text.set(text.replaceAll('\0', ''));
    this.write();
    this.stopSearch();
    // Not in the middle of a character that has two parts.
    const query = this.text()
      .trim()
      .slice(0, MAX_LENGTH)
      .replace(/[\uD800-\uDBFF]$/, '');
    if (query.length < MIN_LENGTH) return;
    this.search = timer(PAUSE)
      .pipe(
        switchMap(() => {
          this.status.set('Searching…');
          return this.api.medications(query);
        }),
      )
      .subscribe({
        next: ({ available, results }) => {
          this.found.set(results);
          const count = this.results().length;
          this.status.set(
            !available
              ? UNAVAILABLE
              : count === 0
                ? 'No result yet. Type the whole name, or use it as you typed it.'
                : count === 1
                  ? '1 result'
                  : `${String(count)} results`,
          );
        },
        error: () => {
          this.status.set(UNAVAILABLE);
        },
      });
  }

  protected leave(): void {
    const state = this.state();
    const { linkId } = this.item();
    this.mouse.afterClick(() => {
      state.visited(linkId);
    });
  }

  protected enter(event: Event): void {
    // This Enter ends a word of an input method, for example for Japanese. The patient still types.
    if ((event as KeyboardEvent).isComposing) return;
    if (!this.item().repeats || this.text().trim() === '') {
      this.leave();
      return;
    }
    // The patient wants to add this one, and not to leave the page.
    event.preventDefault();
    this.addAsTyped();
  }

  protected choose({ system, code, display }: LookupResult): void {
    this.add({ valueCoding: { system, code, display } }, display);
  }

  protected addAsTyped(): void {
    const text = this.text().trim();
    this.add({ valueString: text }, text);
  }

  protected remove(index: number): void {
    const [answer] = this.chosen().slice(index);
    this.chosen.update((all) => all.filter((_, position) => position !== index));
    this.write();
    this.status.set(answer ? `Removed ${this.nameOf(answer)}.` : '');
    this.focusField();
  }

  private add(answer: Answer, name: string): void {
    this.stopSearch();
    this.text.set('');
    if (!this.isChosen(answer)) this.chosen.update((all) => [...all, answer]);
    this.write();
    this.status.set(`Added ${name}.`);
    this.focusField();
  }

  /** The same answer twice is an error for the engine, and it says nothing new. */
  private isChosen(answer: Answer): boolean {
    return this.chosen().some((other) =>
      answer.valueCoding
        ? other.valueCoding?.code === answer.valueCoding.code
        : other.valueString === answer.valueString,
    );
  }

  private write(): void {
    const typed: Answer = { valueString: this.text().trim() };
    const isNew = typed.valueString !== '' && !this.isChosen(typed);
    this.state().setAnswers(this.item().linkId, [...this.chosen(), ...(isNew ? [typed] : [])]);
  }

  private stopSearch(): void {
    this.search?.unsubscribe();
    this.found.set([]);
    this.status.set('');
  }

  /** The pressed button disappears, and the focus must not disappear with it. */
  private focusField(): void {
    afterNextRender(
      () => {
        const next = this.field()?.nativeElement ?? this.host.querySelector('button');
        next?.focus();
      },
      { injector: this.injector },
    );
  }
}
