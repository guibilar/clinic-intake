import { DatePipe, DOCUMENT } from '@angular/common';
import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  Injector,
  input,
  resource,
  untracked,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { IntakeApi } from '../intake/intake-api';
import { FocusOnShow } from '../staff/focus-on-show';
import { pagedList } from '../staff/paged-list';
import { ShowMore } from '../staff/show-more';
import { StaffSession } from '../staff/staff-session';
import { ClinicApi, ResponseFilter } from './clinic-api';
import { startOfDay } from './day';

/** All submitted forms, the newest one first. The address holds the filter, also for the way back from a response. */
@Component({
  selector: 'app-response-list',
  imports: [DatePipe, FocusOnShow, RouterLink, ShowMore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 appFocusOnShow>Submitted forms</h1>
    <form class="filter" (submit)="$event.preventDefault()">
      <div>
        <label for="form">Form</label>
        <select #chosen id="form" (change)="filterBy({ form: chosen.value })">
          <option value="" [selected]="!filter().form">All forms</option>
          @for (option of forms.hasValue() ? forms.value() : []; track option.id) {
            <option [value]="option.id" [selected]="option.id === filter().form">
              {{ option.title }}
            </option>
          }
          @if (isUnnamed()) {
            <option [value]="filter().form" selected>One form</option>
          }
        </select>
      </div>
      <div>
        <label for="flag">Flags</label>
        <select #raised id="flag" (change)="filterBy({ flag: raised.value })">
          @for (option of flags; track option.value) {
            <option [value]="option.value" [selected]="option.value === (flag() ?? '')">
              {{ option.name }}
            </option>
          }
        </select>
      </div>
      <div>
        <label for="from">From</label>
        <input
          #first
          id="from"
          type="date"
          [value]="dayOf(from())"
          (change)="filterByDay('from', first)"
          (blur)="restore(from(), first)"
        />
      </div>
      <div>
        <label for="to">To</label>
        <input
          #last
          id="to"
          type="date"
          [value]="dayOf(to())"
          (change)="filterByDay('to', last)"
          (blur)="restore(to(), last)"
        />
      </div>
    </form>
    <p role="status">{{ summary() }}</p>
    @if (list.page(); as page) {
      <ul aria-label="Submitted forms">
        @for (response of page.items; track response.id) {
          <li class="row">
            <div>
              <a
                [id]="response.id"
                [routerLink]="['/clinic/responses', response.id]"
                queryParamsHandling="preserve"
                (click)="remember(response.id)"
              >
                {{ response.formTitle }}, {{ response.submittedAt | date: 'd MMMM y, HH:mm' }}
              </a>
              <div class="muted">
                {{ response.reviewedBy ? 'Reviewed by ' + response.reviewedBy : 'Not reviewed' }}
              </div>
            </div>
            @if (response.importantFlags || response.otherFlags) {
              <span class="flags">
                @if (response.importantFlags; as count) {
                  <span class="flag important">{{ count }} important</span>
                }
                @if (response.otherFlags; as count) {
                  <span class="flag">{{ count }} for information</span>
                }
              </span>
            }
          </li>
        }
      </ul>
    }
    <app-show-more [list]="list" />
  `,
  styleUrls: ['../staff/staff.css', './clinic.css'],
})
export class ResponseList {
  private readonly api = inject(ClinicApi);
  private readonly intake = inject(IntakeApi);
  private readonly session = inject(StaffSession);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly injector = inject(Injector);

  // From the address.
  readonly form = input<string>();
  readonly flag = input<string>();
  readonly from = input<string>();
  readonly to = input<string>();

  protected readonly flags = [
    { value: '', name: 'All' },
    { value: 'any', name: 'Any flag' },
    { value: 'important', name: 'Important flag' },
  ];

  /** Without the names of the forms, the list still works. */
  protected readonly forms = resource({ loader: () => this.intake.forms() });

  /** Somebody can change the address by hand, so a value that makes no sense is no filter. */
  protected readonly filter = computed<ResponseFilter>(
    () => ({
      form: /^[0-9a-f-]{36}$/i.test(this.form() ?? '') ? this.form() : undefined,
      flag: this.flags.some(({ value }) => value === this.flag()) ? this.flag() : undefined,
      from: startOfDay(this.from()),
      before: startOfDay(this.to(), 1),
    }),
    { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) },
  );

  protected readonly list = pagedList(
    () => (this.session.isClinician() ? this.filter() : undefined),
    (filter: ResponseFilter, cursor) => this.api.list(filter, cursor),
    (error) => this.session.hasEnded(error),
    (filter) => (this.isSame(filter) ? (this.api.opened?.shown ?? 0) : 0),
  );

  /** The form is not in the menu, or the menu did not load. The filter must be visible all the same. */
  protected readonly isUnnamed = computed(() => {
    const { form } = this.filter();
    const known = this.forms.hasValue() ? this.forms.value() : [];
    return form !== undefined && !known.some(({ id }) => id === form);
  });

  protected readonly summary = computed(() => {
    const page = this.list.page();
    if (!page) return this.list.isLoading() ? 'Loading…' : '';
    const count = page.items.length;
    if (count === 0) {
      return Object.values(this.filter()).some(Boolean)
        ? 'No submitted form matches the filter.'
        : 'No patient has submitted a form yet.';
    }
    if (page.next) return `The newest ${String(count)} forms`;
    return count === 1 ? '1 form' : `${String(count)} forms`;
  });

  constructor() {
    // Back from a response: the clinician continues at the same place.
    const returned = effect(() => {
      if (!this.list.page()) return;
      const opened = untracked(() => (this.isSame(this.filter()) ? this.api.opened : null));
      this.api.opened = null;
      returned.destroy();
      if (!opened) return;
      afterNextRender(() => this.document.getElementById(opened.id)?.focus(), {
        injector: this.injector,
      });
    });
  }

  protected remember(id: string): void {
    const shown = this.list.page()?.items.length ?? 0;
    this.api.opened = { id, shown, filter: JSON.stringify(this.filter()) };
  }

  private isSame(filter: ResponseFilter): boolean {
    return this.api.opened?.filter === JSON.stringify(filter);
  }

  /** While somebody types, a date is incomplete or has a year such as 0002. That is not a filter yet. */
  protected filterByDay(name: 'from' | 'to', field: HTMLInputElement): void {
    const isComplete = !field.validity.badInput && (!field.value || startOfDay(field.value));
    if (isComplete) this.filterBy({ [name]: field.value });
  }

  /** The field always shows the filter, so an incomplete date does not stay. */
  protected restore(day: string | undefined, field: HTMLInputElement): void {
    const shown = this.dayOf(day);
    if (field.validity.badInput || field.value !== shown) field.value = shown;
  }

  /** Empty for a text in the address that is not a day, because it is no filter either. */
  protected dayOf(day: string | undefined): string {
    return day && startOfDay(day) ? day : '';
  }

  protected filterBy(change: Record<string, string>): void {
    const [[name, value] = ['', '']] = Object.entries(change);
    void this.router.navigate([], {
      queryParams: { [name]: value || null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }
}
