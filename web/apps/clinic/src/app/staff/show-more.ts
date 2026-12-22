import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  Injector,
  input,
} from '@angular/core';
import { ProblemMessage } from '../core/problem-message';
import { PagedList } from './paged-list';

/** The end of a list that grows page by page: a button for the next page, and what went wrong. Put it after the list. */
@Component({
  selector: 'app-show-more',
  imports: [ProblemMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (list().page()?.next) {
      <button type="button" class="secondary" (click)="more()">Show more</button>
    }
    @if (list().problem(); as problem) {
      <app-problem-message [problem]="problem" />
      @if (!list().page()) {
        <button type="button" (click)="list().reload()">Try again</button>
      }
    }
  `,
})
export class ShowMore {
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  readonly list = input.required<PagedList<unknown>>();

  /** The button moves down or disappears, so the focus goes to the first new entry. */
  protected async more(): Promise<void> {
    const before = this.list().page()?.items.length ?? 0;
    await this.list().more();
    if ((this.list().page()?.items.length ?? 0) <= before) return;
    afterNextRender(
      () => {
        const row = this.host.previousElementSibling?.children[before];
        if (!(row instanceof HTMLElement)) return;
        row.tabIndex = -1;
        row.focus();
      },
      { injector: this.injector },
    );
  }
}
