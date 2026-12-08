import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom, timeout } from 'rxjs';
import { AccountApi } from '../core/account-api.service';
import { Welcome } from '../shared/welcome/welcome';

@Component({
  imports: [FormsModule, RouterLink, Welcome],
  templateUrl: './login.html',
  // Une fois connecté, l'écran d'accueil occupe toute la largeur.
  host: { '[class.account-card]': '!session()' },
})
export class Login implements OnInit {
  private readonly accountApi = inject(AccountApi);

  protected email = '';
  protected password = '';
  protected readonly checkingSession = signal(true);
  protected readonly pending = signal(false);
  protected readonly session = this.accountApi.current;
  protected readonly error = signal('');

  async ngOnInit(): Promise<void> {
    try {
      await firstValueFrom(this.accountApi.session().pipe(timeout(5000)));
    } catch {
      // Pas de session : le formulaire reste affiché.
    } finally {
      this.checkingSession.set(false);
    }
  }

  async login(): Promise<void> {
    if (this.pending() || this.checkingSession() || this.session()) return;

    this.pending.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.accountApi.login({
        email: this.email,
        password: this.password,
      }));
      this.password = '';
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 401
          ? 'Adresse e-mail ou mot de passe incorrect.'
          : 'La connexion a échoué. Réessayez dans un instant.',
      );
    } finally {
      this.pending.set(false);
    }
  }
}
