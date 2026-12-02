import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom, timeout } from 'rxjs';
import { AccountApi, AccountSession } from '../core/account-api.service';

@Component({
  imports: [FormsModule],
  templateUrl: './login.html',
  host: { class: 'account-card' },
})
export class Login implements OnInit {
  private readonly accountApi = inject(AccountApi);

  protected email = '';
  protected password = '';
  protected readonly checkingSession = signal(true);
  protected readonly pending = signal(false);
  protected readonly session = signal<AccountSession | null>(null);
  protected readonly error = signal('');

  async ngOnInit(): Promise<void> {
    try {
      this.session.set(await firstValueFrom(this.accountApi.session().pipe(timeout(5000))));
    } catch {
      this.session.set(null);
    } finally {
      this.checkingSession.set(false);
    }
  }

  async login(): Promise<void> {
    if (this.pending() || this.checkingSession() || this.session()) return;

    this.pending.set(true);
    this.error.set('');
    try {
      const session = await firstValueFrom(this.accountApi.login({
        email: this.email,
        password: this.password,
      }));
      this.session.set(session);
      this.password = '';
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 401
          ? 'Adresse e-mail ou mot de passe incorrect.'
          : 'La connexion a échoué. Réessaie dans un instant.',
      );
    } finally {
      this.pending.set(false);
    }
  }

  async logout(): Promise<void> {
    if (this.pending()) return;

    this.pending.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.accountApi.logout());
      this.session.set(null);
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 401) {
        this.session.set(null);
      } else {
        this.error.set('La déconnexion a échoué. Réessaie dans un instant.');
      }
    } finally {
      this.pending.set(false);
    }
  }
}
