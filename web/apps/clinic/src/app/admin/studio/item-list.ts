import {
  ChangeDetectionStrategy,
  Component,
  computed,
  forwardRef,
  inject,
  input,
} from '@angular/core';
import { AddItem } from './add-item';
import { listAt, Path } from './draft-items';
import { ItemEditor } from './item-editor';
import { Studio } from './studio';

/** The items of one section, or the sections of the form, with a way to add one more. */
@Component({
  selector: 'app-item-list',
  imports: [AddItem, forwardRef(() => ItemEditor)],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ol [attr.aria-label]="label()">
      @for (row of rows(); track row.key) {
        <li>
          <app-item-editor
            [item]="row.item"
            [path]="row.path"
            [key]="row.key"
            [count]="rows().length"
          />
        </li>
      }
    </ol>
    <app-add-item [parent]="path()" />
  `,
  styles: `
    ol {
      margin: 0;
      padding: 0;
      list-style: none;
    }
  `,
})
export class ItemList {
  private readonly studio = inject(Studio);
  readonly path = input.required<Path>();
  readonly label = input.required<string>();
  /** The key stays when an item moves, so its open fields move with it. */
  protected readonly rows = computed(() => {
    const seen = new Set<string>();
    return listAt(this.studio.items(), this.path()).map((item, index) => {
      let key = item.linkId;
      while (seen.has(key)) key += '#';
      seen.add(key);
      return { item, key, path: [...this.path(), index] };
    });
  });
}
