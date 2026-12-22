import { Routes } from '@angular/router';
import { Home } from './home/home';
import type { Intake } from './intake/intake';

export const routes: Routes = [
  { path: '', component: Home },
  {
    path: 'diagnostics',
    title: 'Diagnostics',
    loadComponent: () => import('./diagnostics/diagnostics').then((m) => m.Diagnostics),
  },
  { path: 'intake', pathMatch: 'full', redirectTo: 'intake/1' },
  {
    path: 'intake/:step',
    title: 'Your form',
    loadComponent: () => import('./intake/intake').then((m) => m.Intake),
    canDeactivate: [(page: Intake, _route, _state, next) => page.canLeave(next.url)],
  },
  { path: '**', redirectTo: '' },
];
