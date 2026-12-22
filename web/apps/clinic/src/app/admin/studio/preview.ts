import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  inject,
  Injector,
} from '@angular/core';
import { FormItemView } from '../../renderer/form-item';
import { Studio } from './studio';

/** The draft as patients see it, with the same renderer and rules. Nothing that is typed here is sent or saved. */
@Component({
  selector: 'app-preview',
  imports: [FormItemView],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styleUrl: './studio.css',
  template: `
    <h2>Preview</h2>
    <p class="muted">
      Try the form here. Patients see one section at a time. Nothing is saved, and clinicians get no
      flags.
    </p>
    @let state = studio.preview();
    @for (section of state.definition.item; track section.linkId) {
      <app-form-item [item]="section" [state]="state" />
    } @empty {
      <p>There are no questions yet.</p>
    }
    @if (state.definition.item.length > 0) {
      <div class="actions">
        <button type="button" class="secondary" (click)="check()">Check my answers</button>
        <button type="button" class="secondary" (click)="studio.clearPreview()">
          Clear my answers
        </button>
      </div>
    }
  `,
})
export class Preview {
  protected readonly studio = inject(Studio);
  private readonly injector = inject(Injector);

  protected check(): void {
    const state = this.studio.preview();
    const wrong = state.definition.item.map((section) => state.showErrors(section)).find(Boolean);
    if (!wrong) {
      this.studio.notice.set('Your answers in the preview have no problems.');
      return;
    }
    afterNextRender(() => document.getElementById(`question-${wrong}`)?.focus(), {
      injector: this.injector,
    });
  }
}
