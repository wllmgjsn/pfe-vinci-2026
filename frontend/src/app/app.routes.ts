import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'connexion' },
  { path: 'connexion', loadComponent: () => import('./pages/login').then((page) => page.Login) },
  { path: 'inscription', loadComponent: () => import('./pages/registration').then((page) => page.Registration) },
  { path: 'horaire', loadComponent: () => import('./pages/schedule/schedule').then((page) => page.Schedule) },
  { path: '**', redirectTo: 'connexion' },
];