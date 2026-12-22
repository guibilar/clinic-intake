import { ChangeDetectionStrategy, Component, computed, forwardRef, input } from '@angular/core';
import { FormItem } from '@clinic-intake/form-engine';
import { ChoiceQuestion } from './choice-question';
import { FormState, isQuestion } from './form-state';
import { LookupQuestion } from './lookup-question';
import { TextQuestion } from './text-question';

/** Draws one item of a form, and the items in it. The definition decides everything that appears. */
@Component({
  selector: 'app-form-item',
  imports: [ChoiceQuestion, LookupQuestion, TextQuestion, forwardRef(() => FormItemView)],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (state().enabled().has(item().linkId)) {
      @switch (kind()) {
        @case ('group') {
          <section [attr.aria-labelledby]="id()">
            <h2 [id]="id()">{{ item().text }}</h2>
            @for (child of item().item; track child.linkId) {
              <app-form-item [item]="child" [state]="state()" />
            }
          </section>
        }
        @case ('display') {
          <p class="note">{{ item().text }}</p>
        }
        @case ('choice') {
          <app-choice-question [item]="item()" [state]="state()" />
        }
        @case ('lookup') {
          <app-lookup-question [item]="item()" [state]="state()" />
        }
        @case ('text') {
          <app-text-question [item]="item()" [state]="state()" />
        }
        @default {
          <div class="note" [id]="'question-' + item().linkId" tabindex="-1">
            <p>
              <strong>{{ item().text }}</strong>
            </p>
            <p>This page cannot show this question. Please tell the clinic your answer.</p>
          </div>
        }
      }
    }
  `,
  styles: `
    :host {
      overflow-wrap: anywhere;
    }
    section {
      margin: 1.5rem 0;
      padding-left: 1rem;
      border-left: 3px solid var(--line);
    }
    h2 {
      margin: 0 0 1rem;
      font-size: 1.125rem;
    }
    .note {
      margin: 1.5rem 0;
      padding: 0.75rem 1rem;
      border-left: 4px solid var(--accent);
      background: var(--surface);
    }
    .note p {
      margin: 0.25rem 0;
    }
  `,
})
export class FormItemView {
  readonly item = input.required<FormItem>();
  readonly state = input.required<FormState>();
  protected readonly id = computed(() => `group-${this.item().linkId}`);
  protected readonly kind = computed(() => {
    const { type } = this.item();
    if (type === 'choice' || type === 'boolean') return 'choice';
    if (type === 'open-choice') return 'lookup';
    return isQuestion(this.item()) ? 'text' : type;
  });
}
