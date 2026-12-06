import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AccountApi } from './core/account-api.service';
import { STAFF_ROLES } from './core/staff.guard';

interface Lien {
  url: string;
  texte: string;
}

@Component({
  selector: 'app-root',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  private readonly accountApi = inject(AccountApi);
  private readonly router = inject(Router);

  protected readonly session = this.accountApi.current;
  protected readonly error = signal('');

  /** Uniquement les pages qui existent déjà. */
  protected readonly liens = computed<Lien[]>(() => {
    const role = this.session()?.role ?? '';
    if (role === 'Client') {
      return [{ url: '/historique-reservations', texte: 'Historique des réservations' }];
    }

    if (role === 'Coach') {
      return [{ url: '/mon-planning', texte: 'Mon planning' }];
    }

    return STAFF_ROLES.includes(role)
      ? [
          { url: '/search-client', texte: 'Rechercher un client' },
          { url: '/create-client-profile', texte: 'Nouveau client' },
        ]
      : [];
  });

  protected deconnecter(): void {
    this.error.set('');
    this.accountApi.logout().subscribe({
      next: () => void this.router.navigateByUrl('/connexion'),
      error: (error: HttpErrorResponse) => {
        if (error.status === 401) {
          void this.router.navigateByUrl('/connexion');
        } else {
          this.error.set('La déconnexion a échoué. Réessaie dans un instant.');
        }
      },
    });
  }
}
