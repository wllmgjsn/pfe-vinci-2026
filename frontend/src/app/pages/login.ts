import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AccountSessionState } from '../core/account-session.service';

@Component({
  imports: [FormsModule, RouterLink],
  templateUrl: './login.html',
  host: { class: 'account-card' },
})
export class Login {
  private readonly account = inject(AccountSessionState);

  protected email = '';
  protected password = '';
  protected readonly checkingSession = this.account.checkingSession;
  protected readonly pending = this.account.pending;
  protected readonly session = this.account.session;
  protected readonly error = signal('');

  async login(): Promise<void> {
    if (this.pending() || this.checkingSession() || this.session()) return;

    this.error.set('');
    try {
      await this.account.login({
        email: this.email,
        password: this.password,
      });
      this.password = '';
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 401
          ? 'Adresse e-mail ou mot de passe incorrect.'
          : 'La connexion a échoué. Réessaie dans un instant.',
      );
    }
  }
}
