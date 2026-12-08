import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';

/** Écart par rapport au centre (en rem), diamètre et départ de chaque bulle. */
const BULLES = [
  { x: -10, y: -4, taille: 3, delai: 0.4 },
  { x: 8, y: -6, taille: 1.6, delai: 0.55 },
  { x: 11, y: 0.5, taille: 3.6, delai: 0.45 },
  { x: 7, y: 5.5, taille: 1.2, delai: 0.65 },
  { x: -8, y: 4.5, taille: 2.2, delai: 0.5 },
  { x: -12.5, y: 1, taille: 0.9, delai: 0.7 },
];

const ROLES: Record<string, string> = {
  Admin: 'Administrateur',
  Student: 'Étudiant',
};

/** Écran d'accueil animé affiché après la connexion. */
@Component({
  selector: 'app-welcome',
  imports: [RouterLink],
  templateUrl: './welcome.html',
  styleUrl: './welcome.css',
  host: { class: 'accueil' },
})
export class Welcome {
  protected readonly bulles = BULLES;
  readonly firstName = input.required<string>();
  readonly role = input.required<string>();

  protected readonly roleLabel = computed(() => ROLES[this.role()] ?? this.role());

  /** Raccourci propre au rôle, en plus de l'horaire. */
  protected readonly shortcut = computed(() => {
    switch (this.role()) {
      case 'Client':
        return { url: '/historique-reservations', text: 'Mes séances' };
      case 'Coach':
        return { url: '/mon-planning', text: 'Mon planning' };
      default:
        return { url: '/search-client', text: 'Rechercher un client' };
    }
  });
}
