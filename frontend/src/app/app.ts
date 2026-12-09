import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, ElementRef, inject, signal, viewChild } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AccountApi } from './core/account-api.service';
import { NotificationBell } from './pages/notifications/notification-bell';
import { STAFF_ROLES } from './core/staff.guard';
import { LOGGED_OUT } from './core/guest.guard';
import { Ui } from './core/ui.service';

interface Lien {
  url: string;
  texte: string;
}

@Component({
  selector: 'app-root',
  imports: [NotificationBell, RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  private readonly accountApi = inject(AccountApi);
  private readonly router = inject(Router);
  private readonly dialogue = viewChild.required<ElementRef<HTMLDialogElement>>('dialogue');

  protected readonly ui = inject(Ui);
  protected readonly session = this.accountApi.current;
  protected readonly error = signal('');

  constructor() {
    effect(() => {
      const dialogue = this.dialogue().nativeElement;
      if (this.ui.confirmation() && !dialogue.open) {
        dialogue.returnValue = '';
        dialogue.showModal();
      }
    });
  }

  /** Uniquement les pages qui existent déjà. */
  protected readonly liens = computed<Lien[]>(() => {
    const account = this.session();
    if (account?.mustChangePassword) return [];

    const role = account?.role ?? '';
    if (role === 'Client') {
      return [{ url: '/historique-reservations', texte: 'Mes séances' }];
    }

    return STAFF_ROLES.includes(role)
      ? [
          { url: '/search-client', texte: 'Rechercher un client' },
          { url: '/create-client-profile', texte: 'Nouveau client' },
          ...(role === 'Admin'
            ? [
                { url: '/gestion/planning', texte: 'Planning' },
                { url: '/justificatifs', texte: 'Justificatifs' },
                { url: '/gestion/comptes', texte: 'Gestion des comptes' },
              ]
            : []),
        ]
      : [];
  });

  protected deconnecter(): void {
    this.error.set('');
    this.accountApi.logout().subscribe({
      next: () => this.quitter(),
      error: (error: HttpErrorResponse) => {
        if (error.status === 401) {
          this.quitter();
        } else {
          this.error.set('La déconnexion a échoué. Réessayez dans un instant.');
        }
      },
    });
  }

  /** L'en-tête et la page changent ensemble, dans le même fondu. */
  private quitter(): void {
    void this.router
      .navigateByUrl('/', { info: LOGGED_OUT })
      .finally(() => this.accountApi.forgetSession());
  }
}
