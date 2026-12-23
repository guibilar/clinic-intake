import { inject, Injectable } from '@angular/core';
import { Title } from '@angular/platform-browser';
import { RouterStateSnapshot, TitleStrategy } from '@angular/router';

/** Every page title says that this is a demo. */
@Injectable({ providedIn: 'root' })
export class PageTitle extends TitleStrategy {
  private readonly title = inject(Title);
  private page: string | undefined;
  private coverName: string | null = null;

  override updateTitle(snapshot: RouterStateSnapshot): void {
    this.setPage(this.buildTitle(snapshot));
  }

  /** For a page whose name comes from its content. */
  setPage(page: string | undefined): void {
    this.page = page;
    this.show();
  }

  /** For something that stands in the place of the page. Null when the page is there again. */
  cover(name: string | null): void {
    this.coverName = name;
    this.show();
  }

  private show(): void {
    const name = this.coverName ?? this.page;
    this.title.setTitle(name ? `${name} – Clinic Intake (demo)` : 'Clinic Intake (demo)');
  }
}
