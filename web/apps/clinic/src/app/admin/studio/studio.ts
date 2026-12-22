import {
  afterNextRender,
  computed,
  inject,
  Injectable,
  Injector,
  linkedSignal,
  resource,
  signal,
  untracked,
} from '@angular/core';
import { AdminSection, DefinitionError } from '@clinic-intake/api-client';
import { FormDefinition, FormItem } from '@clinic-intake/form-engine';
import { problemOf } from '../../core/api-problem';
import { FormState } from '../../renderer/form-state';
import { StaffSession } from '../../staff/staff-session';
import { AdminApi, Kind } from '../admin-api';
import { fromText, toText } from '../definition-text';
import { Content } from './compare';
import { conditionText, FindQuestion, quote } from './describe';
import {
  changeItem,
  changeList,
  DraftItem,
  isBefore,
  isQuestionType,
  itemAt,
  listAt,
  Path,
  Pin,
  pinOf,
  swap,
  walk,
  whyNotEditable,
} from './draft-items';

export interface SavedDraft {
  readonly title: string;
  readonly text: string;
  /** The next save names it. */
  readonly revision: string;
}

export interface Listed extends DefinitionError {
  /** Only when several forms are published together. */
  readonly form?: string;
}

/**
 * The draft that an editor shows. Its text is the only state: each view reads the items from the text, and each change
 * writes it. So the views always agree, and a save sends exactly what the JSON view shows.
 */
@Injectable()
export class Studio {
  private readonly api = inject(AdminApi);
  private readonly session = inject(StaffSession);
  private readonly injector = inject(Injector);

  readonly kind = signal<Kind>('forms');
  readonly saved = signal<SavedDraft>({ title: '', text: '[]', revision: '' });
  readonly title = linkedSignal(() => this.saved().title);
  readonly text = linkedSignal(() => this.saved().text);
  readonly changed = computed(
    () => this.title() !== this.saved().title || this.text() !== this.saved().text,
  );

  /** What patients get now, or null when there is nothing. */
  readonly published = signal<Content | null>(null);
  readonly errors = signal<readonly Listed[]>([]);
  /** The result of the last action, for the status line. */
  readonly notice = signal('');
  /** The items whose fields are visible, by key. */
  private readonly open = signal<ReadonlySet<string>>(new Set());

  private readonly parsed = computed<readonly DraftItem[] | string>(() => {
    const items = fromText(this.text());
    if (typeof items === 'string') return items;
    return whyNotEditable(items) ?? (items as readonly DraftItem[]);
  });
  /** Why only the JSON view can show this draft, or null. */
  readonly obstacle = computed(() => {
    const parsed = this.parsed();
    return typeof parsed === 'string' ? parsed : null;
  });
  readonly items = computed<readonly DraftItem[]>(() => {
    const parsed = this.parsed();
    return typeof parsed === 'string' ? [] : parsed;
  });

  /** The shared sections that a form can use. A section cannot contain another one. */
  readonly library = resource({
    params: () => (this.kind() === 'forms' && this.session.isAdmin() ? {} : undefined),
    loader: () => this.api.sections().catch((error: unknown) => this.fail(error)),
  });
  readonly sections = computed<readonly AdminSection[]>(() =>
    this.library.hasValue() ? this.library.value() : [],
  );
  /** Null for a version that does not exist. */
  private readonly loaded = new Map<string, Content | null>();
  /** The sections that this draft uses, as one text, so a change in another part of the draft loads nothing. */
  private readonly pins = computed(() =>
    [
      ...new Set(
        walk(this.items())
          .flatMap(({ item }) => pinOf(item) ?? [])
          .map(keyOf),
      ),
    ].join(' '),
  );
  private readonly sectionContents = resource({
    params: () => (this.library.hasValue() ? this.pins() : undefined),
    loader: async ({ params }) => {
      const ids = new Map(this.sections().map(({ slug, id }) => [slug, id]));
      await Promise.all(
        params.split(' ').map(async (key) => {
          const [slug = '', number] = key.split('|');
          const id = ids.get(slug);
          if (key === '' || this.loaded.has(key)) return;
          const content = await (id ? this.sectionVersion(id, Number(number)) : null);
          this.loaded.set(key, content);
        }),
      );
      return new Map(this.loaded);
    },
  });

  /** The draft as patients get it: with the questions of the shared sections. */
  private readonly complete = computed(() => this.withSections(this.items()));
  readonly find = computed<FindQuestion>(() => {
    const byId = new Map(walk(this.complete()).map(({ item }) => [item.linkId, item]));
    return (linkId) => byId.get(linkId);
  });

  private readonly definition = computed<FormDefinition>(() => {
    const title = this.title();
    // The questions of a section alone appear as patients see them: in a section.
    const section: DraftItem = { linkId: 'preview', type: 'group', text: title };
    const items = this.complete();
    return {
      resourceType: 'Questionnaire',
      url: 'https://example.org/clinic-intake/forms/preview',
      version: '1',
      title,
      status: 'active',
      extension: [],
      item: (this.kind() === 'forms' ? items : [{ ...section, item: items }]).map(toFormItem),
    };
  });
  /** The preview keeps its answers while the form around them changes. */
  readonly preview = linkedSignal<FormDefinition, FormState>({
    source: this.definition,
    computation: (definition, previous) =>
      untracked(() => previous?.value.withDefinition(definition) ?? new FormState(definition, [])),
  });

  clearPreview(): void {
    this.preview.set(new FormState(this.definition(), []));
  }

  /** Forgets everything about the earlier draft, when the editor opens another one. */
  reset(kind: Kind): void {
    this.kind.set(kind);
    this.saved.set({ title: '', text: '[]', revision: '' });
    this.published.set(null);
    this.errors.set([]);
    this.notice.set('');
    this.open.set(new Set());
    this.clearPreview();
  }

  readonly sectionsFailed = computed(
    () => this.library.status() === 'error' || this.sectionContents.status() === 'error',
  );

  /** After a new sign-in, or when the admin asks. */
  reloadFailed(): void {
    if (this.library.status() === 'error') this.library.reload();
    if (this.sectionContents.status() === 'error') this.sectionContents.reload();
  }

  isOpen(key: string): boolean {
    return this.open().has(key);
  }

  setOpen(key: string, isOpen: boolean): void {
    this.open.update((open) => {
      const next = new Set(open);
      if (isOpen) next.add(key);
      else next.delete(key);
      return next;
    });
  }

  /** The problems of one item. Two items with the same linkId both show them. */
  problemsOf(linkId: string): readonly Listed[] {
    return this.errors().filter((error) => error.linkId === linkId && !error.form);
  }

  setFields(path: Path, fields: Partial<DraftItem>): void {
    const linkId = itemAt(this.items(), path)?.linkId;
    this.write(changeItem(this.items(), path, fields));
    // The next check decides. Until then, an old problem beside a corrected field only confuses.
    this.errors.update((errors) => errors.filter((error) => error.linkId !== linkId));
  }

  /** Adds an item at the end of a list, and opens it. */
  add(parent: Path, item: DraftItem): void {
    const index = listAt(this.items(), parent).length;
    this.write(changeList(this.items(), parent, (list) => [...list, item]));
    this.setOpen(item.linkId, true);
    this.notice.set(`Added: ${this.nameOf(item)}.`);
    this.focus(fieldId([...parent, index], 'toggle'));
  }

  move(path: Path, by: 1 | -1, control: string): void {
    const parent = path.slice(0, -1);
    const from = path.at(-1) ?? 0;
    const count = listAt(this.items(), parent).length;
    const to = from + by;
    if (to < 0 || to >= count) return;
    this.write(changeList(this.items(), parent, (list) => swap(list, from, to)));
    this.notice.set(`Moved to position ${String(to + 1)} of ${String(count)}.`);
    // The browser drops the focus when an element moves.
    this.focus(fieldId([...parent, to], control));
  }

  remove(path: Path): void {
    const item = itemAt(this.items(), path);
    if (!item || !confirm(this.removalQuestion(item, path))) return;
    const parent = path.slice(0, -1);
    this.write(
      changeList(this.items(), parent, (list) => list.filter((_, i) => i !== path.at(-1))),
    );
    this.notice.set(`Removed: ${this.nameOf(item)}.`);
    this.errors.update((errors) => errors.filter((error) => error.linkId !== item.linkId));
    const left = listAt(this.items(), parent).length;
    this.focus(
      left > 0
        ? fieldId([...parent, Math.min(path.at(-1) ?? 0, left - 1)], 'toggle')
        : fieldId(parent, 'add-type'),
    );
  }

  /** Opens an item, with everything around it, and moves the focus to it. */
  show(linkId: string): void {
    const found = walk(this.items()).find(({ item }) => item.linkId === linkId);
    if (!found) return;
    this.setOpen(linkId, true);
    this.focus(fieldId(found.path, 'toggle'));
  }

  /** The questions that a condition of this item can use, those of shared sections included. */
  questionsBefore(path: Path): readonly DraftItem[] {
    // The position of a question of a shared section starts with the position of that section.
    return walk(this.complete())
      .filter((entry) => isQuestionType(entry.item.type) && isBefore(entry.path, path))
      .map(({ item }) => item);
  }

  /**
   * All IDs that a new item cannot have. An ID keeps its meaning, so the ID of a removed question is not free while
   * patients still see that question.
   */
  usedIds(): ReadonlySet<string> {
    const items = [...this.complete(), ...this.withSections(this.published()?.item ?? [])];
    return new Set(walk(items).map(({ item }) => item.linkId));
  }

  nameOf(item: DraftItem): string {
    const pin = pinOf(item);
    if (pin) return this.sections().find(({ slug }) => slug === pin.slug)?.title ?? pin.slug;
    return item.text?.trim() ? item.text : item.linkId;
  }

  private withSections(items: readonly DraftItem[]): readonly DraftItem[] {
    const contents = this.sectionContents.hasValue()
      ? this.sectionContents.value()
      : new Map<string, Content | null>();
    const complete = (item: DraftItem): DraftItem => {
      const pin = pinOf(item);
      if (!pin) return item.item ? { ...item, item: item.item.map(complete) } : item;
      const { linkId, type, enableWhen, enableBehavior } = item;
      const content = contents.get(keyOf(pin));
      const text = content?.title ?? this.nameOf(item);
      const missing: DraftItem = {
        linkId: `${linkId}-missing`,
        type: 'display',
        text:
          content === null
            ? 'This version of the shared section does not exist.'
            : 'The questions of this shared section are not loaded.',
      };
      return { linkId, type, enableWhen, enableBehavior, text, item: content?.item ?? [missing] };
    };
    return items.map(complete);
  }

  private removalQuestion(item: DraftItem, path: Path): string {
    const removed = new Set(walk(this.withSections([item])).map((entry) => entry.item.linkId));
    const users = walk(this.items()).filter(
      (entry) =>
        !path.every((index, depth) => entry.path[depth] === index) &&
        entry.item.enableWhen?.some(({ question }) => removed.has(question)),
    );
    const inside = item.item ? ' and everything in it' : '';
    const warning = users.map((entry) => `\n${quote(this.nameOf(entry.item))} depends on it.`);
    return `Remove ${quote(this.nameOf(item))}${inside}?${warning.join('')}`;
  }

  /** A draft can name a version that nobody published. */
  isMissing(pin: Pin): boolean {
    return this.sectionContents.hasValue() && this.sectionContents.value().get(keyOf(pin)) === null;
  }

  conditionTexts(item: DraftItem): string {
    const texts = item.enableWhen?.map((condition) => conditionText(condition, this.find())) ?? [];
    return texts.join(item.enableBehavior === 'any' ? ', or ' : ', and ');
  }

  /** A field can show a text without a value, such as "12e". The draft does not have it, so it must not stay visible. */
  restore(field: HTMLInputElement, value: string | number): void {
    if (!field.validity.badInput) return;
    field.value = String(value);
    this.notice.set('That was not complete, so the field has its earlier value again.');
  }

  focusField(path: Path, name: string): void {
    this.focus(fieldId(path, name));
  }

  /** The result of an earlier action is not true for the new content. */
  edit(content: { readonly title?: string; readonly text?: string }): void {
    if (content.title !== undefined) this.title.set(content.title);
    if (content.text !== undefined) this.text.set(content.text);
    this.notice.set('');
  }

  private write(items: readonly DraftItem[]): void {
    this.edit({ text: toText(items) });
  }

  private focus(id: string): void {
    afterNextRender(() => document.getElementById(id)?.focus(), { injector: this.injector });
  }

  private async sectionVersion(id: string, number: number): Promise<Content | null> {
    try {
      return (await this.api.version('sections', id, number)) as Content;
    } catch (error) {
      return problemOf(error).status === 404 ? null : this.fail(error);
    }
  }

  private fail(error: unknown): never {
    this.session.hasEnded(error);
    throw error;
  }
}

/** The ID of an element of the page. It comes from the position, because a linkId can be wrong or appear twice. */
export function fieldId(path: Path, name: string): string {
  return ['item', ...path, name].join('-');
}

function keyOf({ slug, number }: Pin): string {
  return `${slug}|${String(number)}`;
}

/** A draft can miss a text, but the renderer uses it as the name of a field or a section. */
function toFormItem(item: DraftItem): FormItem {
  return {
    ...item,
    text: item.text?.trim() ? item.text : '(no text)',
    item: item.item?.map(toFormItem),
  };
}
