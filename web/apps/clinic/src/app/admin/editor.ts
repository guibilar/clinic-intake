import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  linkedSignal,
  resource,
  signal,
  untracked,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { DefinitionError, DependentForm } from '@clinic-intake/api-client';
import { ApiProblem, toApiProblem } from '../core/api-problem';
import { PageTitle } from '../core/page-title';
import { ProblemMessage } from '../core/problem-message';
import { AdminApi, Kind, problemOf } from './admin-api';
import { fromText, problemText, toText } from './definition-text';
import { FocusOnShow } from './focus-on-show';
import { StaffSession } from './staff-session';

interface Version {
  readonly id?: string;
  readonly number: number;
  readonly publishedAt: string;
  readonly publishedBy?: string;
  readonly active?: boolean;
}

interface Listed extends DefinitionError {
  /** Only when several forms are published together. */
  readonly form?: string;
}

/** Edits the draft of one form or shared section as JSON, publishes it, and moves between its versions. */
@Component({
  selector: 'app-editor',
  imports: [DatePipe, FocusOnShow, ProblemMessage, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(window:beforeunload)': 'warnBeforeUnload($event)' },
  templateUrl: './editor.html',
  styleUrl: './admin.css',
})
export class Editor {
  private readonly api = inject(AdminApi);
  private readonly session = inject(StaffSession);
  private readonly pageTitle = inject(PageTitle);

  /** Both come from the address. */
  readonly kind = input.required<Kind>();
  readonly id = input.required<string>();

  protected readonly isForm = computed(() => this.kind() === 'forms');
  protected readonly draft = resource({
    params: () => ({ kind: this.kind(), id: this.id() }),
    loader: async ({ params: { kind, id } }) => {
      try {
        const { content, revision } = await this.api.draft(kind, id);
        this.pageTitle.setPage(content.title);
        return { title: content.title, text: toText(content.item), revision };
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

  /** What the page shows. The next save names the revision. */
  protected readonly saved = linkedSignal(() =>
    this.draft.hasValue() ? this.draft.value() : { title: '', text: '', revision: '' },
  );
  protected readonly title = linkedSignal(() => this.saved().title);
  protected readonly text = linkedSignal(() => this.saved().text);
  protected readonly changed = computed(
    () => this.title() !== this.saved().title || this.text() !== this.saved().text,
  );

  protected readonly busy = signal(false);
  protected readonly result = signal('');
  protected readonly refusal = signal('');
  protected readonly errors = signal<readonly Listed[]>([]);
  protected readonly outdated = signal(false);
  protected readonly problem = signal<ApiProblem | null>(null);
  protected readonly problemText = problemText;

  constructor() {
    // The session can end before a page is complete, so a new sign-in loads the rest.
    effect(() => {
      if (!this.session.isAdmin()) return;
      untracked(() => {
        if (this.draft.status() === 'error') this.draft.reload();
        if (this.history.status() === 'error') this.history.reload();
      });
    });
    // A link can open another form in the same editor.
    effect(() => {
      this.id();
      untracked(() => {
        this.clear();
        this.outdated.set(false);
      });
    });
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
      if (await this.saveDraft())
        this.result.set('The draft is saved. Patients do not see it yet.');
    });
  }

  protected check(): Promise<void> {
    return this.run(async () => {
      if (!(await this.saveDraft())) return;
      this.errors.set(await this.api.check(this.kind(), this.id()));
      if (this.errors().length === 0) this.result.set('The draft has no problems.');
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
    const revision = await this.api.save(
      this.kind(),
      this.id(),
      { title: content.title, item },
      this.saved().revision,
    );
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
