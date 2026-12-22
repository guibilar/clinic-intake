import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { compare } from './compare';
import { Studio } from './studio';

/** What changes for patients when an admin publishes the draft. */
@Component({
  selector: 'app-comparison',
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './studio.css',
  template: `
    @if (studio.published()) {
      <h2 id="changes">Changes since version {{ version() }}</h2>
      <ul class="changes" aria-labelledby="changes">
        @for (change of changes(); track $index) {
          <li>
            <strong>{{ change.kind }}:</strong> {{ change.name }}
            <dl>
              @for (detail of change.details; track detail.label) {
                <div>
                  <dt>{{ detail.label }}</dt>
                  @if (detail.before !== undefined) {
                    <dd>
                      <span class="visually-hidden">Before: </span><del>{{ detail.before }}</del>
                    </dd>
                  }
                  @if (detail.after !== undefined) {
                    <dd>
                      <span class="visually-hidden">Now: </span><ins>{{ detail.after }}</ins>
                    </dd>
                  }
                </div>
              }
            </dl>
          </li>
        }
      </ul>
      @if (changes().length === 0) {
        <p>This draft is the same as version {{ version() }}.</p>
      }
    } @else if (version()) {
      <p>Version {{ version() }} is not loaded yet.</p>
    } @else {
      <p>There is no published version, so everything in this draft is new.</p>
    }
  `,
})
export class Comparison {
  protected readonly studio = inject(Studio);
  /** The version that patients get now. Null before the first publication. */
  readonly version = input.required<number | null>();
  protected readonly changes = computed(() => {
    const published = this.studio.published();
    if (!published) return [];
    return compare(published, { title: this.studio.title(), item: this.studio.items() });
  });
}
