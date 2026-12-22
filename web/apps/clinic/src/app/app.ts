import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink, RouterOutlet } from '@angular/router';

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterOutlet],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p class="demo-notice">
      <strong>Demo.</strong> Use invented information only. Do not enter real health data.
    </p>
    <header><a routerLink="/">Clinic Intake</a></header>
    <main><router-outlet /></main>
  `,
  styles: `
    .demo-notice {
      margin: 0;
      padding: 0.5rem 1rem;
      background: var(--notice);
      text-align: center;
    }
    header,
    main {
      max-width: 44rem;
      margin: 0 auto;
      padding: 1rem;
    }
    header a {
      font-weight: 700;
      text-decoration: none;
    }
  `,
})
export class App {}
