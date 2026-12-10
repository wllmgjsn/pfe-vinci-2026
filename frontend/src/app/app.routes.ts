import { Routes } from '@angular/router';
import { authGuard } from './core/auth.guard';
import { clientGuard } from './core/client.guard';
import { staffGuard } from './core/staff.guard';
import { adminGuard } from './core/admin.guard';
import { guestGuard } from './core/guest.guard';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    canActivate: [guestGuard],
    loadComponent: () => import('./pages/home/home').then((page) => page.Home),
  },
  {
    path: 'dashboard',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/signed-in-home/signed-in-home').then((page) => page.SignedInHome),
  },
  { path: 'connexion', loadComponent: () => import('./pages/login').then((page) => page.Login) },
  {
    path: 'mot-de-passe-oublie',
    loadComponent: () => import('./pages/request-password-reset').then((page) => page.RequestPasswordReset),
  },
  {
    path: 'reinitialiser-mot-de-passe',
    loadComponent: () => import('./pages/reset-password').then((page) => page.ResetPassword),
  },
  { path: 'inscription', loadComponent: () => import('./pages/registration').then((page) => page.Registration) },
  {
    path: 'formules',
    loadComponent: () =>
      import('./pages/subscription-activities').then((page) => page.SubscriptionActivities),
  },
  {
    path: 'formules/:activity',
    loadComponent: () => import('./pages/subscription-plans').then((page) => page.SubscriptionPlans),
  },
  {
    path: 'formules/:planId/achat',
    canActivate: [clientGuard],
    loadComponent: () =>
      import('./pages/subscription-purchase/subscription-purchase').then((page) => page.SubscriptionPurchase),
  },
  {
    path: 'horaires/:sessionId/seance-unique',
    canActivate: [clientGuard],
    loadComponent: () =>
      import('./pages/single-session-payment/single-session-payment').then((page) => page.SingleSessionPayment),
  },
  { path: 'horaires', loadComponent: () => import('./pages/schedule/schedule').then((page) => page.Schedule) },
  {
    path: 'profil',
    canActivate: [authGuard],
    loadComponent: () => import('./pages/profile/profile-page').then((page) => page.ProfilePage),
  },
  {
    path: 'historique-reservations',
    canActivate: [clientGuard],
    loadComponent: () =>
      import('./pages/reservation-history/reservation-history').then((page) => page.ReservationHistory),
  },
  {
    path: 'create-client-profile',
    canActivate: [staffGuard],
    loadComponent: () => import('./pages/create-profile').then((page) => page.UserProfileCreationForm),
  },
  {
    path: 'search-client',
    canActivate: [staffGuard],
    loadComponent: () => import('./pages/search-client/search-client').then((page) => page.SearchClient),
  },
  {
    path: 'clients/:id',
    canActivate: [staffGuard],
    loadComponent: () => import('./pages/profile/profile-page').then((page) => page.ProfilePage),
  },
  {
    path: 'gestion/planning',
    canActivate: [adminGuard],
    loadComponent: () => import('./pages/planning-hub/planning-hub').then((page) => page.PlanningHub),
  },
  {
    path: 'gestion/comptes',
    canActivate: [adminGuard],
    loadComponent: () => import('./pages/staff-accounts/staff-accounts').then((page) => page.StaffAccounts),
  },
  {
    path: 'justificatifs',
    canActivate: [adminGuard],
    loadComponent: () => import('./pages/justificatifs/justificatifs').then((page) => page.Justificatifs),
  },
  {
    path: 'clients/:id/paiement-cash',
    canActivate: [staffGuard],
    loadComponent: () => import('./pages/cash-payment/cash-payment').then((page) => page.CashPayment),
  },
  {
    path: 'notifications',
    canActivate: [authGuard],
    loadComponent: () =>
      import('./pages/notifications/notifications-page').then((page) => page.NotificationsPage),
  },
  { path: '**', redirectTo: 'connexion' },
];