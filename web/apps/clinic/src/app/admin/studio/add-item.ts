import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import {
  DraftItem,
  itemAt,
  LOOKUP_SOURCE,
  MAX_DEPTH,
  newId,
  Path,
  pinExtension,
} from './draft-items';
import { quote, typeName } from './describe';
import { fieldId, Studio } from './studio';

type NewItem = Pick<DraftItem, 'type' | 'repeats' | 'extension'>;

const QUESTIONS: readonly NewItem[] = [
  { type: 'boolean' },
  { type: 'choice' },
  { type: 'choice', repeats: true },
  {
    type: 'open-choice',
    repeats: true,
    extension: [{ url: LOOKUP_SOURCE, valueCode: 'medications' }],
  },
  { type: 'string' },
  { type: 'text' },
  { type: 'integer' },
  { type: 'decimal' },
  { type: 'date' },
  { type: 'display' },
];

/** Adds an item at the end of a list. */
@Component({
  selector: 'app-add-item',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './studio.css',
  template: `
    <fieldset class="add">
      <legend>{{ legend() }}</legend>
      <div class="fields">
        <div>
          <label [for]="id('add-type')">Type</label>
          <select #type [id]="id('add-type')" (change)="choice.set(type.selectedIndex)">
            @for (option of options(); track option.name) {
              <option [selected]="$index === choice()">{{ option.name }}</option>
            }
          </select>
        </div>
        @if (!selected()?.pin) {
          <div class="wide">
            <label [for]="id('add-text')">Text</label>
            <input
              #text
              autocomplete="off"
              [id]="id('add-text')"
              [attr.aria-invalid]="refusal() !== ''"
              [attr.aria-describedby]="refusal() ? id('add-error') : null"
              (keydown.enter)="$event.preventDefault(); add(text)"
            />
          </div>
          <button type="button" class="secondary" (click)="add(text)">Add</button>
        } @else {
          <button type="button" class="secondary" (click)="add()">Add</button>
        }
      </div>
      @if (refusal(); as refusal) {
        <p class="error" role="alert" [id]="id('add-error')">{{ refusal }}</p>
      }
    </fieldset>
  `,
})
export class AddItem {
  private readonly studio = inject(Studio);
  readonly parent = input.required<Path>();
  protected readonly choice = signal(0);
  protected readonly refusal = signal('');
  protected readonly isForm = computed(() => this.studio.kind() === 'forms');

  protected readonly legend = computed(() => {
    const parent = itemAt(this.studio.items(), this.parent());
    if (parent) return `Add to ${quote(this.studio.nameOf(parent))}`;
    return this.isForm() ? 'Add a section' : 'Add a question';
  });

  protected readonly options = computed(() => {
    const depth = this.parent().length + 1;
    const section = { name: 'Section', item: { type: 'group' } as NewItem, pin: undefined };
    if (this.isForm() && depth === 1) {
      const shared = this.studio
        .sections()
        .flatMap(({ slug, title, latestVersion }) =>
          latestVersion ? [{ title, pin: { slug, number: latestVersion } }] : [],
        );
      return [
        section,
        ...shared.map(({ title, pin }) => ({
          name: `Shared section: ${title}`,
          item: { type: 'group' } as NewItem,
          pin,
        })),
      ];
    }
    const questions = QUESTIONS.map((item) => ({
      name: typeName({ linkId: '', ...item }),
      item,
      pin: undefined,
    }));
    // The items of a shared section are one level deeper in a form.
    const limit = this.isForm() ? MAX_DEPTH : MAX_DEPTH - 1;
    return depth < limit ? [...questions, { ...section, name: 'Group of questions' }] : questions;
  });
  protected readonly selected = computed(() => this.options()[this.choice()]);

  protected id(name: string): string {
    return fieldId(this.parent(), name);
  }

  protected add(field?: HTMLInputElement): void {
    const selected = this.selected();
    const text = field?.value.trim() ?? '';
    if (!selected) return;
    if (!selected.pin && text === '') {
      this.refusal.set('Enter the text that patients read.');
      field?.focus();
      return;
    }
    this.refusal.set('');
    if (field) field.value = '';
    const { item, pin } = selected;
    const linkId = newId(pin ? `${pin.slug}-section` : text, this.studio.usedIds());
    this.studio.add(
      this.parent(),
      pin ? { linkId, type: 'group', extension: [pinExtension(pin)] } : { linkId, text, ...item },
    );
  }
}
