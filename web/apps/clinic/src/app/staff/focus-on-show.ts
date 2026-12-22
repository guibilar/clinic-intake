import { afterNextRender, Directive, ElementRef, inject } from '@angular/core';

/** Moves the focus to the heading of a new page, so a screen reader reads it and the keyboard starts there. */
@Directive({ selector: 'h1[appFocusOnShow]', host: { tabindex: '-1' } })
export class FocusOnShow {
  constructor() {
    const heading = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    afterNextRender(() => {
      heading.focus();
    });
  }
}
