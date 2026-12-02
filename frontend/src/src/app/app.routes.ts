import { Routes } from '@angular/router';
import { STAFF, TOUS } from './core/auth.service';
import { accueil, roles } from './core/guards';

const auth = () => import('./pages/auth');
const client = () => import('./pages/client');
const compte = () => import('./pages/compte');
const equipe = () => import('./pages/equipe');
const gestion = () => import('./pages/gestion');

export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [accueil], children: [] },
  { path: 'connexion', loadComponent: () => auth().then((m) => m.Connexion) },
  { path: 'inscription', loadComponent: () => auth().then((m) => m.Inscription) },
  { path: 'mot-de-passe', loadComponent: () => auth().then((m) => m.MotDePasse) },

  {
    path: 'horaire',
    canActivate: [roles('client')],
    loadComponent: () => client().then((m) => m.Horaire),
  },
  {
    path: 'formules',
    canActivate: [roles(...TOUS)],
    loadComponent: () => client().then((m) => m.Formules),
  },
  {
    path: 'paiement',
    canActivate: [roles('client')],
    loadComponent: () => client().then((m) => m.Paiement),
  },
  {
    path: 'reservations',
    canActivate: [roles('client')],
    loadComponent: () => client().then((m) => m.MesReservations),
  },

  {
    path: 'notifications',
    canActivate: [roles('client', 'gestionnaire')],
    loadComponent: () => compte().then((m) => m.Notifications),
  },
  {
    path: 'profil',
    canActivate: [roles(...TOUS)],
    loadComponent: () => compte().then((m) => m.ProfilPage),
  },

  {
    path: 'equipe',
    canActivate: [roles(...STAFF)],
    children: [
      { path: 'seances', loadComponent: () => equipe().then((m) => m.Seances) },
      { path: 'seances/:id', loadComponent: () => equipe().then((m) => m.SeanceDetail) },
      { path: 'clients', loadComponent: () => equipe().then((m) => m.Clients) },
      { path: 'clients/:id', loadComponent: () => equipe().then((m) => m.ClientDetail) },
      { path: 'paiements', loadComponent: () => equipe().then((m) => m.Paiements) },
    ],
  },
  {
    path: 'gestion',
    canActivate: [roles('gestionnaire')],
    children: [
      { path: 'horaire', loadComponent: () => gestion().then((m) => m.GestionHoraire) },
      { path: 'conges', loadComponent: () => gestion().then((m) => m.Conges) },
      { path: 'etudiants', loadComponent: () => gestion().then((m) => m.Etudiants) },
    ],
  },
  { path: '**', redirectTo: '' },
];
