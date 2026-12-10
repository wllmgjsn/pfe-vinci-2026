import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { STAFF_ROLES } from '../../../core/staff.guard';
import { PlanningCoverageBanner } from '../../../shared/planning-coverage-banner/planning-coverage-banner';

/** Kineline tints for the icon square. */
export type Teinte = 'petrole' | 'lagon' | 'profond' | 'fluo';

export interface Tuile {
  url: string;
  titre: string;
  teinte: Teinte;
  /** SVG path drawn with a stroke in a 24 × 24 box. */
  icone: string;
}

const HORAIRES: Tuile = {
  url: '/horaires',
  titre: 'Horaires',
  teinte: 'petrole',
  icone: 'M7 3v4M17 3v4M3 9h18M5 5h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2z',
};

const FORMULES: Tuile = {
  url: '/formules',
  titre: 'Formules',
  teinte: 'fluo',
  icone: 'M3 7a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2v3a2 2 0 0 0 0 4v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-3a2 2 0 0 0 0-4zM14 5v14',
};

const CLIENT: Tuile[] = [
  HORAIRES,
  {
    url: '/historique-reservations',
    titre: 'Mes séances',
    teinte: 'lagon',
    icone: 'M9 6h11M9 12h11M9 18h11M4 6l1 1 2-2M4 12l1 1 2-2M4 18l1 1 2-2',
  },
  FORMULES,
];

const EQUIPE: Tuile[] = [
  {
    url: '/search-client',
    titre: 'Rechercher un client',
    teinte: 'profond',
    icone: 'M11 4a7 7 0 1 0 0 14a7 7 0 0 0 0-14zM20 20l-4-4',
  },
  {
    url: '/create-client-profile',
    titre: 'Nouveau client',
    teinte: 'lagon',
    icone: 'M10 4a4 4 0 1 0 0 8a4 4 0 0 0 0-8zM3 20c0-3.9 3.1-6 7-6s7 2.1 7 6M19 8v6M16 11h6',
  },
  HORAIRES,
  FORMULES,
];

const ADMIN: Tuile[] = [
  {
    url: '/gestion/planning',
    titre: 'Planning',
    teinte: 'fluo',
    icone: 'M12 3a9 9 0 1 0 0 18a9 9 0 0 0 0-18zM12 7v5l3 2',
  },
  {
    url: '/justificatifs',
    titre: 'Justificatifs',
    teinte: 'petrole',
    icone: 'M6 3h8l4 4v14H6zM14 3v4h4M9 12h6M9 16h6',
  },
  {
    url: '/gestion/comptes',
    titre: 'Gestion du personnel',
    teinte: 'profond',
    icone:
      'M9 4a3.5 3.5 0 1 0 0 7a3.5 3.5 0 0 0 0-7zM2 20c0-3.5 3-5.5 7-5.5s7 2 7 5.5M16 4.5a3.5 3.5 0 0 1 0 6.5M18 14.8c2.4.6 4 2.3 4 5.2',
  },
];

/** Returns only the pages the role may open. The backend still checks the role on every request. */
export function tuilesPour(role: string): Tuile[] {
  if (role === 'Client') return CLIENT;
  if (role === 'Admin') return [...EQUIPE.slice(0, 2), ...ADMIN, ...EQUIPE.slice(2)];
  return STAFF_ROLES.includes(role) ? EQUIPE : [HORAIRES, FORMULES];
}

/** Grid of app-style tiles that replaces the header links once signed in. */
@Component({
  selector: 'app-dashboard',
  imports: [PlanningCoverageBanner, RouterLink],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.css',
  host: { '[class.anime]': 'animated()' },
})
export class Dashboard {
  readonly role = input.required<string>();
  /** Tiles appear one after another once the panel has slid in. */
  readonly animated = input(false);
  protected readonly tuiles = computed(() => tuilesPour(this.role()));
}
