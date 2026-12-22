import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { Condition, ItemType, Operator } from '@clinic-intake/form-engine';
import { operatorName } from './describe';
import { DraftItem, isComplete, orNone, Path } from './draft-items';
import { fieldId, Studio } from './studio';

/** The two directions of `exists` are two choices, because "exists is no" is not a sentence. */
type Test = Exclude<Operator, 'exists'> | 'answered' | 'unanswered';

const ORDERED: ReadonlySet<ItemType> = new Set<ItemType>(['integer', 'decimal', 'date']);
const EQUALITY: readonly Test[] = ['=', '!='];
const ORDER: readonly Test[] = ['>', '>=', '<', '<='];
const EXISTENCE: readonly Test[] = ['answered', 'unanswered'];

/** The conditions that decide if patients see an item. */
@Component({
  selector: 'app-condition-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './studio.css',
  template: `
    <fieldset>
      <legend>When patients see it</legend>
      @if (rows().length === 0) {
        <p class="muted">Always{{ path().length > 1 ? ', when its section is visible' : '' }}.</p>
      } @else if (rows().length > 1) {
        <label [for]="id('behavior')">Show it when</label>
        <select
          #behavior
          [id]="id('behavior')"
          (change)="setBehavior(behavior.value === 'any' ? 'any' : 'all')"
        >
          <option value="all" [selected]="item().enableBehavior === 'all'">
            all of these are true
          </option>
          <option value="any" [selected]="item().enableBehavior === 'any'">
            at least one of these is true
          </option>
        </select>
      } @else {
        <p class="muted">Show it only when this is true:</p>
      }
      @for (row of rows(); track $index) {
        <div class="fields condition" role="group" [attr.aria-label]="'Condition ' + ($index + 1)">
          <div class="wide">
            <label [for]="id('question-' + $index)">Question</label>
            <select
              #question
              [id]="id('question-' + $index)"
              (change)="setQuestion($index, question.value)"
            >
              @if (!row.isEarlier) {
                <option selected [value]="row.condition.question">
                  {{ row.question ? 'Not earlier in the form: ' + row.question.text : 'Choose…' }}
                </option>
              }
              @for (earlier of questions(); track $index) {
                <option
                  [value]="earlier.linkId"
                  [selected]="row.isEarlier && earlier.linkId === row.condition.question"
                >
                  {{ earlier.text || earlier.linkId }}
                </option>
              }
            </select>
          </div>
          @if (row.question; as asked) {
            <div>
              <label [for]="id('test-' + $index)">Test</label>
              <select #test [id]="id('test-' + $index)" (change)="setTest($index, test.value)">
                @for (option of row.tests; track option.test) {
                  <option [value]="option.test" [selected]="option.test === row.test">
                    {{ option.name }}
                  </option>
                }
              </select>
            </div>
            @if (row.condition.operator !== 'exists') {
              <div>
                <label [for]="id('value-' + $index)">Answer</label>
                @switch (asked.type) {
                  @case ('boolean') {
                    <select
                      #yes
                      [id]="id('value-' + $index)"
                      (change)="setValue($index, { answerBoolean: yes.value === 'true' })"
                    >
                      @if (row.condition.answerBoolean === undefined) {
                        <option selected>Choose…</option>
                      }
                      <option value="true" [selected]="row.condition.answerBoolean === true">
                        Yes
                      </option>
                      <option value="false" [selected]="row.condition.answerBoolean === false">
                        No
                      </option>
                    </select>
                  }
                  @case ('choice') {
                    <select
                      #option
                      [id]="id('value-' + $index)"
                      (change)="setOption($index, asked, option.selectedIndex)"
                    >
                      <option [selected]="row.option < 0">Choose…</option>
                      @for (option of asked.answerOption; track $index) {
                        <option [selected]="row.option === $index">
                          {{ option.valueCoding.display || option.valueCoding.code }}
                        </option>
                      }
                    </select>
                  }
                  @case ('string') {
                    <input
                      #words
                      autocomplete="off"
                      [id]="id('value-' + $index)"
                      [value]="row.condition.answerString ?? ''"
                      (input)="setValue($index, { answerString: words.value || undefined })"
                    />
                  }
                  @case ('text') {
                    <input
                      #words
                      autocomplete="off"
                      [id]="id('value-' + $index)"
                      [value]="row.condition.answerString ?? ''"
                      (input)="setValue($index, { answerString: words.value || undefined })"
                    />
                  }
                  @case ('date') {
                    <input
                      #date
                      type="date"
                      [id]="id('value-' + $index)"
                      [value]="row.condition.answerDate ?? ''"
                      (change)="readField($index, asked, date)"
                      (blur)="studio.restore(date, row.condition.answerDate ?? '')"
                    />
                  }
                  @default {
                    <input
                      #number
                      type="number"
                      step="any"
                      [id]="id('value-' + $index)"
                      [value]="row.condition.answerInteger ?? row.condition.answerDecimal ?? ''"
                      (change)="readField($index, asked, number)"
                      (blur)="
                        studio.restore(
                          number,
                          row.condition.answerInteger ?? row.condition.answerDecimal ?? ''
                        )
                      "
                    />
                  }
                }
              </div>
            }
          }
          <button
            type="button"
            class="tool"
            [attr.aria-label]="'Remove condition ' + ($index + 1)"
            (click)="remove($index)"
          >
            ×
          </button>
          @if (row.isBroken) {
            <p class="hint">
              {{
                row.question
                  ? 'Patients answer this question later in the form. Choose an earlier one.'
                  : 'This question does not exist. Choose another one.'
              }}
            </p>
          } @else if (!row.isComplete) {
            <p class="hint">
              This condition is not complete, so patients would never see the item.
            </p>
          } @else if (row.condition.operator === '!=') {
            <p class="hint">“Is not” is also true when the patient gave no answer.</p>
          }
        </div>
      }
      @if (questions().length > 0) {
        <button type="button" class="secondary" [id]="id('add-condition')" (click)="add()">
          Add a condition
        </button>
      } @else {
        <p class="muted">A condition needs an earlier question, and there is none.</p>
      }
    </fieldset>
  `,
})
export class ConditionEditor {
  protected readonly studio = inject(Studio);
  readonly item = input.required<DraftItem>();
  readonly path = input.required<Path>();

  protected readonly questions = computed(() => this.studio.questionsBefore(this.path()));
  protected readonly rows = computed(() => {
    const earlier = new Set(this.questions().map(({ linkId }) => linkId));
    return (this.item().enableWhen ?? []).map((condition) => {
      const question = this.studio.find()(condition.question);
      const expected = condition.answerCoding;
      const test: Test =
        condition.operator !== 'exists'
          ? condition.operator
          : condition.answerBoolean === false
            ? 'unanswered'
            : 'answered';
      return {
        condition,
        question,
        test,
        tests: testsFor(question, test),
        isEarlier: earlier.has(condition.question),
        isBroken: condition.question !== '' && !earlier.has(condition.question),
        isComplete: isComplete(condition),
        option:
          question?.answerOption?.findIndex(
            ({ valueCoding: { code, system } }) =>
              code === expected?.code && (system ?? '') === (expected.system ?? ''),
          ) ?? -1,
      };
    });
  });

  protected id(name: string): string {
    return fieldId(this.path(), name);
  }

  protected add(): void {
    const conditions = this.item().enableWhen ?? [];
    this.write([...conditions, { question: '', operator: '=' }]);
    this.studio.focusField(this.path(), `question-${String(conditions.length)}`);
  }

  protected remove(index: number): void {
    this.write((this.item().enableWhen ?? []).filter((_, position) => position !== index));
    this.studio.focusField(this.path(), 'add-condition');
  }

  protected setBehavior(enableBehavior: 'all' | 'any'): void {
    this.studio.setFields(this.path(), { enableBehavior });
  }

  /** Another question needs another value, so the old one goes. */
  protected setQuestion(index: number, linkId: string): void {
    const type = this.studio.find()(linkId)?.type;
    if (type === 'open-choice') {
      this.replace(index, () => ({ question: linkId, operator: 'exists', answerBoolean: true }));
      return;
    }
    const isYesNo = type === 'boolean';
    this.replace(index, () => ({
      question: linkId,
      operator: '=',
      ...(isYesNo && { answerBoolean: true }),
    }));
  }

  protected setTest(index: number, test: string): void {
    this.replace(index, (condition) => {
      const { question } = condition;
      if (test === 'answered' || test === 'unanswered')
        return { question, operator: 'exists', answerBoolean: test === 'answered' };
      const operator = test as Operator;
      if (condition.operator !== 'exists') return { ...condition, operator };
      const isYesNo = this.studio.find()(question)?.type === 'boolean';
      return { question, operator, ...(isYesNo && { answerBoolean: true }) };
    });
  }

  protected setValue(index: number, value: Partial<Condition>): void {
    this.replace(index, ({ question, operator }) => ({ question, operator, ...value }));
  }

  /** The first entry of the list is "Choose". */
  protected setOption(index: number, question: DraftItem, selected: number): void {
    const coding = question.answerOption?.[selected - 1]?.valueCoding;
    // The label belongs to the question, so a condition holds only the code.
    const { system, code } = coding ?? {};
    this.setValue(index, code === undefined ? {} : { answerCoding: { system, code } });
  }

  protected readField(index: number, question: DraftItem, field: HTMLInputElement): void {
    if (field.validity.badInput) return;
    const { value } = field;
    if (value === '') this.setValue(index, {});
    else if (question.type === 'date') this.setValue(index, { answerDate: value });
    else if (question.type === 'integer') this.setValue(index, { answerInteger: Number(value) });
    else this.setValue(index, { answerDecimal: Number(value) });
  }

  private replace(index: number, change: (condition: Condition) => Condition): void {
    this.write(
      (this.item().enableWhen ?? []).map((condition, position) =>
        position === index ? change(condition) : condition,
      ),
    );
  }

  private write(conditions: readonly Condition[]): void {
    this.studio.setFields(this.path(), {
      enableWhen: orNone(conditions),
      enableBehavior: conditions.length > 1 ? (this.item().enableBehavior ?? 'all') : undefined,
    });
  }
}

/** The tests that fit the type of the question, and the present one, even when it does not fit. */
function testsFor(question: DraftItem | undefined, present: Test) {
  const type = question?.type;
  // The answer can be any code or text, so only its existence makes a useful condition.
  const tests: Test[] =
    type === 'open-choice'
      ? [...EXISTENCE]
      : [...EQUALITY, ...(type && ORDERED.has(type) ? ORDER : []), ...EXISTENCE];
  if (!tests.includes(present)) tests.push(present);
  return tests.map((test) => ({
    test,
    name:
      test === 'answered'
        ? 'has an answer'
        : test === 'unanswered'
          ? 'has no answer'
          : operatorName(test, type),
  }));
}
