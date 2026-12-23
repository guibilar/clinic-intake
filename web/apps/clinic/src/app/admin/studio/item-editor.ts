import {
  ChangeDetectionStrategy,
  Component,
  computed,
  forwardRef,
  inject,
  input,
} from '@angular/core';
import { AnswerOption } from '@clinic-intake/form-engine';
import { problemText } from '../definition-text';
import { ConditionEditor } from './condition-editor';
import { flagTexts, typeName } from './describe';
import {
  DraftItem,
  isQuestionType,
  labelOf,
  limitOf,
  MAX_VALUE,
  MIN_VALUE,
  newId,
  AUTOFILL,
  NOT_IN_FUTURE,
  orNone,
  Path,
  pinExtension,
  pinOf,
  swap,
  withExtension,
} from './draft-items';
import { ItemList } from './item-list';
import { fieldId, Studio } from './studio';

/** One item: a line that is always visible, its fields when it is open, and the items in it. */
@Component({
  selector: 'app-item-editor',
  imports: [ConditionEditor, forwardRef(() => ItemList)],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './studio.css',
  templateUrl: './item-editor.html',
})
export class ItemEditor {
  protected readonly studio = inject(Studio);
  readonly item = input.required<DraftItem>();
  readonly path = input.required<Path>();
  readonly key = input.required<string>();
  /** The number of items in the same list. */
  readonly count = input.required<number>();

  protected readonly index = computed(() => this.path().at(-1) ?? 0);
  protected readonly isOpen = computed(() => this.studio.isOpen(this.key()));
  protected readonly name = computed(() => this.studio.nameOf(this.item()));
  protected readonly pin = computed(() => pinOf(this.item()));
  protected readonly isGroup = computed(() => this.item().type === 'group' && !this.pin());
  protected readonly isQuestion = computed(() => isQuestionType(this.item().type));
  protected readonly isNumber = computed(() => ['integer', 'decimal'].includes(this.item().type));
  protected readonly isDate = computed(() => this.item().type === 'date');
  protected readonly isText = computed(() =>
    ['string', 'text', 'open-choice'].includes(this.item().type),
  );
  protected readonly isBirthDate = computed(
    () => this.item().extension?.some(({ url }) => url === AUTOFILL) ?? false,
  );
  protected readonly notInFuture = computed(
    () => this.item().extension?.some(({ url }) => url === NOT_IN_FUTURE) ?? false,
  );
  protected readonly summary = computed(() => {
    const item = this.item();
    const pin = this.pin();
    const parts = [pin ? `${typeName(item)}, version ${String(pin.number)}` : typeName(item)];
    if (item.required) parts.push('required');
    if (item.enableWhen?.length) parts.push('conditional');
    return parts.join(', ');
  });
  protected readonly conditions = computed(() => this.studio.conditionTexts(this.item()));
  protected readonly flags = computed(() => flagTexts(this.item()));
  protected readonly problems = computed(() =>
    this.studio
      .problemsOf(this.item().linkId)
      .map((problem) => problemText(problem.code, this.item())),
  );
  /** The newest version of the shared section, when the draft uses an older one. */
  protected readonly newerVersion = computed(() => {
    const pin = this.pin();
    const latest = this.studio.sections().find(({ slug }) => slug === pin?.slug)?.latestVersion;
    return pin && latest && (latest > pin.number || this.studio.isMissing(pin)) ? latest : null;
  });
  protected readonly minimum = computed(() => limitOf(this.item(), MIN_VALUE));
  protected readonly maximum = computed(() => limitOf(this.item(), MAX_VALUE));
  protected readonly minValue = MIN_VALUE;
  protected readonly maxValue = MAX_VALUE;
  protected readonly labelOf = labelOf;

  protected id(name: string): string {
    return fieldId(this.path(), name);
  }

  protected set(fields: Partial<DraftItem>): void {
    this.studio.setFields(this.path(), fields);
  }

  protected useVersion(number: number): void {
    const pin = this.pin();
    if (!pin) return;
    this.set({ extension: [pinExtension({ ...pin, number })] });
    // The button disappears, and the focus must not disappear with it.
    this.studio.focusField(this.path(), 'toggle');
  }

  protected setLimit(url: string, field: HTMLInputElement): void {
    // The field shows a part of a date or a wrong number. It has no value yet.
    if (field.validity.badInput) return;
    const { type } = this.item();
    const number = Number(field.value);
    const value = this.isDate()
      ? { valueDate: field.value }
      : type === 'integer'
        ? { valueInteger: number }
        : { valueDecimal: number };
    this.set(withExtension(this.item(), url, field.value === '' ? null : value));
  }

  protected setMaxLength(field: HTMLInputElement): void {
    if (field.validity.badInput) return;
    this.set({ maxLength: field.value === '' ? undefined : Number(field.value) });
  }

  protected setBirthDate(on: boolean): void {
    this.set(withExtension(this.item(), AUTOFILL, on ? { valueCode: 'bday' } : null));
  }

  protected setNotInFuture(on: boolean): void {
    this.set(withExtension(this.item(), NOT_IN_FUTURE, on ? { valueBoolean: true } : null));
  }

  protected addOption(field: HTMLInputElement): void {
    const display = field.value.trim();
    field.focus();
    if (display === '') return;
    const options = this.item().answerOption ?? [];
    const code = newId(display, new Set(options.map(({ valueCoding }) => valueCoding.code)));
    this.set({ answerOption: [...options, { valueCoding: { code, display } }] });
    field.value = '';
    this.studio.notice.set(`Added: ${display}.`);
  }

  /** The code stays, because answers and conditions use it. */
  protected renameOption(index: number, display: string): void {
    this.setOptions((options) =>
      options.map((option, position) =>
        position === index ? { valueCoding: { ...option.valueCoding, display } } : option,
      ),
    );
  }

  protected removeOption(index: number, addField: HTMLInputElement): void {
    this.setOptions((options) => options.filter((_, position) => position !== index));
    this.studio.notice.set('Removed the option.');
    addField.focus();
  }

  protected moveOption(index: number): void {
    this.setOptions((options) => swap(options, index, index - 1));
    this.studio.notice.set(`Moved to position ${String(index)}.`);
    this.studio.focusField(this.path(), `option-up-${String(index - 1)}`);
  }

  private setOptions(change: (options: readonly AnswerOption[]) => readonly AnswerOption[]): void {
    this.set({ answerOption: orNone(change(this.item().answerOption ?? [])) });
  }
}
