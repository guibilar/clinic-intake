import { DatePipe } from '@angular/common';
import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  input,
  resource,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { DependentForm } from '@clinic-intake/api-client';
import { ApiProblem, problemOf, toApiProblem } from '../core/api-problem';
import { PageTitle } from '../core/page-title';
import { ProblemMessage } from '../core/problem-message';
import { FocusOnShow } from '../staff/focus-on-show';
import { StaffSession } from '../staff/staff-session';
import { AdminApi, Kind } from './admin-api';
import { fromText, problemText, toText } from './definition-text';
import { Content } from './studio/compare';
import { Comparison } from './studio/comparison';
import { walk } from './studio/draft-items';
import { ItemList } from './studio/item-list';
import { Preview } from './studio/preview';
import { Listed, Studio } from './studio/studio';

interface Version {
  readonly id?: string;
  readonly number: number;
  readonly publishedAt: string;
  readonly publishedBy?: string;
  readonly active?: boolean;
}

type View = 'edit' | 'preview' | 'compare' | 'json';

const VIEWS: readonly { readonly view: View; readonly name: string }[] = [
  { view: 'edit', name: 'Edit' },
  { view: 'preview', name: 'Preview' },
  { view: 'compare', name: 'Changes' },
  { view: 'json', name: 'JSON' },
];

/** Edits the draft of one form or shared section, publishes it, and moves between its versions. */
@Component({
  selector: 'app-editor',
  imports: [Comparison, DatePipe, FocusOnShow, ItemList, Preview, ProblemMessage, RouterLink],
  providers: [Studio],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:beforeunload)': 'warnBeforeUnload($event)' },
  templateUrl: './editor.html',
  styleUrls: ['../staff/staff.css', './editor.css'],
})
export class Editor {
  private readonly api = inject(AdminApi);
  private readonly session = inject(StaffSession);
  private readonly pageTitle = inject(PageTitle);
  protected readonly studio = inject(Studio);

  /** Both come from the address. */
  readonly kind = input.required<Kind>();
  readonly id = input.required<string>();

  protected readonly isForm = computed(() => this.kind() === 'forms');
  protected readonly draft = resource({
    params: () => ({ kind: this.kind(), id: this.id() }),
    loader: async ({ params: { kind, id }, abortSignal }) => {
      try {
        const { content, revision } = await this.api.draft(kind, id);
        // A link opened another form in the meantime.
        if (abortSignal.aborted) return false;
        this.pageTitle.setPage(content.title);
        this.studio.saved.set({ title: content.title, text: toText(content.item), revision });
        return true;
      } catch (error) {
        this.fail(error);
        throw error;
      }
    },
  });
  private readonly history = resource({
    params: () => ({ kind: this.kind(), id: this.id() }),
    loader: async ({ params: { kind, id } }) => {
      try {
        const [versions, dependents] = await Promise.all([
          this.api.versions(kind, id),
          kind === 'forms' ? [] : this.api.dependents(id),
        ]);
        return { versions, dependents };
      } catch (error) {
        this.fail(error);
        throw error;
      }
    },
  });
  protected readonly versions = computed<readonly Version[]>(() =>
    this.history.hasValue() ? this.history.value().versions : [],
  );
  protected readonly dependents = computed<readonly DependentForm[]>(() =>
    this.history.hasValue() ? this.history.value().dependents : [],
  );

  /** The version that patients get now. A shared section has no active version, so its newest one counts. */
  protected readonly publishedNumber = computed(() => {
    const version = this.isForm()
      ? this.versions().find(({ active }) => active)
      : this.versions()[0];
    return version?.number ?? null;
  });
  private readonly published = resource({
    params: () => {
      const number = this.publishedNumber();
      return number === null ? undefined : { kind: this.kind(), id: this.id(), number };
    },
    loader: async ({ params: { kind, id, number } }) => {
      try {
        return (await this.api.version(kind, id, number)) as Content;
      } catch (error) {
        this.fail(error);
        throw error;
      }
    },
  });

  protected readonly views = VIEWS;
  protected readonly view = signal<View>('edit');
  protected readonly saved = this.studio.saved;
  protected readonly title = this.studio.title;
  protected readonly text = this.studio.text;
  protected readonly changed = this.studio.changed;
  protected readonly result = this.studio.notice;
  protected readonly errors = this.studio.errors;

  protected readonly busy = signal(false);
  protected readonly refusal = signal('');
  /** Counts the checks that found problems. A correction makes the list shorter, and must not move the page. */
  private readonly failures = signal(0);
  protected readonly outdated = signal(false);
  protected readonly problem = signal<ApiProblem | null>(null);

  private readonly alerts = viewChild.required<ElementRef<HTMLElement>>('alerts');

  constructor() {
    // The actions stay visible on a long page, but the reason why one of them failed is at the top.
    afterRenderEffect(() => {
      const failed = this.refusal() !== '' || this.outdated() || this.problem() !== null;
      if (failed || this.failures()) this.alerts().nativeElement.scrollIntoView();
    });
    // The session can end before a page is complete, so a new sign-in loads the rest.
    effect(() => {
      if (!this.session.isAdmin()) return;
      untracked(() => {
        if (this.draft.status() === 'error') this.draft.reload();
        if (this.history.status() === 'error') this.history.reload();
        if (this.published.status() === 'error') this.published.reload();
        this.studio.reloadFailed();
      });
    });
    effect(() => {
      this.studio.published.set(this.published.hasValue() ? this.published.value() : null);
    });
    // A link can open another form in the same editor.
    effect(() => {
      this.id();
      const kind = this.kind();
      untracked(() => {
        this.studio.reset(kind);
        this.view.set('edit');
        this.clear();
        this.outdated.set(false);
      });
    });
  }

  /** True when the item is in the studio, and not inside a shared section. */
  protected isListed(linkId: string | undefined): boolean {
    return walk(this.studio.items()).some(({ item }) => item.linkId === linkId);
  }

  protected textOf(error: Listed): string {
    const found = walk(this.studio.items()).find(({ item }) => item.linkId === error.linkId);
    return problemText(error.code, error.form ? undefined : found?.item);
  }

  protected showItem(linkId: string): void {
    this.view.set('edit');
    this.studio.show(linkId);
  }

  canLeave(): boolean {
    return (
      !this.changed() || confirm('Your changes are not saved. Do you want to leave this page?')
    );
  }

  protected warnBeforeUnload(event: BeforeUnloadEvent): void {
    if (this.changed()) event.preventDefault();
  }

  protected save(): Promise<void> {
    return this.run(async () => {
      if (!(await this.saveDraft())) return;
      // The admin can type during the save.
      this.result.set(
        this.changed()
          ? 'The draft is saved, but without your last changes.'
          : 'The draft is saved. Patients do not see it yet.',
      );
    });
  }

  protected check(): Promise<void> {
    return this.run(async () => {
      if (!(await this.saveDraft())) return;
      this.errors.set(await this.api.check(this.kind(), this.id()));
      if (this.errors().length > 0) this.failures.update((count) => count + 1);
      else this.result.set('The draft has no problems.');
    });
  }

  protected publish(): Promise<void> {
    return this.runAndReload(async () => {
      if (!(await this.saveDraft())) return;
      const { number } = await this.api.publish(this.kind(), this.id(), this.saved().revision);
      this.result.set(
        this.isForm()
          ? `Version ${String(number)} is active. New patients get it now.`
          : `Version ${String(number)} is published. No form uses it yet.`,
      );
    });
  }

  protected activate(version: Version): Promise<void> {
    return this.runAndReload(async () => {
      if (!version.id) return;
      await this.api.activate(this.id(), version.id);
      this.result.set(`Version ${String(version.number)} is active. New patients get it now.`);
    });
  }

  protected publishDependents(): Promise<void> {
    return this.runAndReload(async () => {
      const latest = this.versions()[0]?.number ?? 0;
      const forms = await this.api.publishDependents(this.id(), latest);
      const names = forms.map(({ slug }) => slug).join(', ');
      this.result.set(
        names
          ? `New patients get version ${String(latest)} of this section in: ${names}.`
          : 'Another admin updated these forms already.',
      );
    });
  }

  /** Another admin changed the draft. The text of this page is lost, so the admin decides when. */
  protected loadAgain(): void {
    this.outdated.set(false);
    this.draft.reload();
    this.clear();
    this.history.reload();
  }

  /** False when the text is not correct JSON. */
  private async saveDraft(): Promise<boolean> {
    if (!this.changed()) return true;
    const item = fromText(this.text());
    if (typeof item === 'string') {
      this.refusal.set(item);
      return false;
    }
    const content = { title: this.title(), text: this.text() };
    const id = this.id();
    const revision = await this.api.save(
      this.kind(),
      this.id(),
      { title: content.title, item },
      this.saved().revision,
    );
    // A link opened another form in the meantime, and that one must not get this text.
    if (this.id() !== id) return false;
    // The admin can type during the save, and that text must stay.
    const typed = { title: this.title(), text: this.text() };
    this.saved.set({ ...content, revision });
    this.title.set(typed.title);
    this.text.set(typed.text);
    return true;
  }

  /** Afterwards, also when an answer was lost, the page shows what the API has now. */
  private runAndReload(action: () => Promise<void>): Promise<void> {
    return this.run(async () => {
      try {
        await action();
      } finally {
        this.history.reload();
      }
    });
  }

  private clear(): void {
    this.result.set('');
    this.refusal.set('');
    this.errors.set([]);
    this.problem.set(null);
  }

  /** One action at a time, with one place for its result. */
  private async run(action: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.clear();
    try {
      await action();
    } catch (error) {
      this.fail(error);
    } finally {
      this.busy.set(false);
    }
  }

  private fail(error: unknown): void {
    if (this.session.hasEnded(error)) return;
    const { status, code, errors } = problemOf(error);
    if (status === 404) {
      this.refusal.set('This page does not exist. Choose a form or section from the list.');
    } else if (status === 412) {
      this.outdated.set(true);
    } else if (code === 'definition_rejected') {
      const slugs = new Map(this.dependents().map((form) => [form.id, form.slug]));
      this.errors.set(errors.map((e) => ({ ...e, form: e.formId && slugs.get(e.formId) })));
      this.failures.update((count) => count + 1);
    } else if (code === 'no_changes') {
      this.refusal.set('There is nothing to publish: the published version has the same content.');
    } else if (code === 'not_latest_version') {
      this.refusal.set('Another admin published this section again. Load this page again.');
    } else if (code === 'draft_rejected') {
      this.refusal.set('The title is too long, or a text or number cannot be stored.');
    } else if (code === 'request_too_large') {
      this.refusal.set('The draft is too large.');
    } else {
      this.problem.set(toApiProblem(error));
    }
  }
}
