import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';

/** Écran d'accueil animé affiché après la connexion. */
@Component({
  selector: 'app-welcome',
  imports: [RouterLink],
  templateUrl: './welcome.html',
  styleUrl: './welcome.css',
  host: { class: 'accueil' },
})
export class Welcome {
  readonly firstName = input.required<string>();
  readonly role = input.required<string>();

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
