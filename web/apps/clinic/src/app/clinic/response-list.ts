import { DatePipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  input,
  resource,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { ProblemMessage } from '../core/problem-message';
import { IntakeApi } from '../intake/intake-api';
import { FocusOnShow } from '../staff/focus-on-show';
import { pagedList } from '../staff/paged-list';
import { StaffSession } from '../staff/staff-session';
import { ClinicApi, ResponseFilter } from './clinic-api';
import { startOfDay } from './day';

/** All submitted forms, the newest one first. The address holds the filter, so "back" returns to the same list. */
@Component({
  selector: 'app-response-list',
  imports: [DatePipe, FocusOnShow, ProblemMessage, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h1 appFocusOnShow>Submitted forms</h1>
    <form class="filter" (submit)="$event.preventDefault()">
      <div>
        <label for="form">Form</label>
        <select #chosen id="form" (change)="filterBy({ form: chosen.value })">
          <option value="" [selected]="!form()">All forms</option>
          @for (option of forms.hasValue() ? forms.value() : []; track option.id) {
            <option [value]="option.id" [selected]="option.id === form()">
              {{ option.title }}
            </option>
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
          [value]="from() ?? ''"
          (change)="filterBy({ from: first.value })"
        />
      </div>
      <div>
        <label for="to">To</label>
        <input
          #last
          id="to"
          type="date"
          [value]="to() ?? ''"
          (change)="filterBy({ to: last.value })"
        />
      </div>
    </form>
    <p role="status">{{ summary() }}</p>
    @if (list.page(); as page) {
      <ul aria-label="Submitted forms">
        @for (response of page.items; track response.id) {
          <li class="row">
            <div>
              <a [routerLink]="['/clinic/responses', response.id]" queryParamsHandling="preserve">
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
      @if (page.next) {
        <button type="button" class="secondary" (click)="list.more()">Show more</button>
      }
    }
    @if (list.problem(); as problem) {
      <app-problem-message [problem]="problem" />
      @if (!list.page()) {
        <button type="button" (click)="list.reload()">Try again</button>
      }
    }
  `,
  styleUrls: ['../staff/staff.css', './clinic.css'],
})
export class ResponseList {
  private readonly api = inject(ClinicApi);
  private readonly intake = inject(IntakeApi);
  private readonly session = inject(StaffSession);
  private readonly router = inject(Router);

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
  private readonly filter = computed<ResponseFilter>(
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
  );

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

  protected filterBy(change: Record<string, string>): void {
    const [[name, value] = ['', '']] = Object.entries(change);
    void this.router.navigate([], {
      queryParams: { [name]: value || null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }
}
