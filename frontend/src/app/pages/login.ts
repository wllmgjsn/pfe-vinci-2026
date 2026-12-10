import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom, timeout } from 'rxjs';
import { AccountApi } from '../core/account-api.service';
import { Ui } from '../core/ui.service';
import { SIGNED_IN } from './signed-in-home/signed-in-home';

@Component({
  imports: [FormsModule, RouterLink],
  templateUrl: './login.html',
  host: { '[class.account-card]': '!session()' },
})
export class Login implements OnInit {
  private readonly accountApi = inject(AccountApi);
  private readonly router = inject(Router);
  private readonly ui = inject(Ui);

  // Set when the client comes straight from the registration page.
  private readonly registeredEmail: unknown =
    inject(Router).currentNavigation()?.extras.state?.['registeredEmail'];

  protected email = typeof this.registeredEmail === 'string' ? this.registeredEmail : '';
  protected readonly registered = signal(typeof this.registeredEmail === 'string');
  protected password = '';
  protected newPassword = '';
  protected confirmNewPassword = '';
  protected readonly checkingSession = signal(true);
  protected readonly pending = signal(false);
  protected readonly changingPassword = signal(false);
  protected readonly session = this.accountApi.current;
  protected readonly error = signal('');
  protected readonly passwordChangeError = signal('');

  async ngOnInit(): Promise<void> {
    try {
      const session = await firstValueFrom(this.accountApi.session().pipe(timeout(5000)));
      if (!session.mustChangePassword) {
        void this.router.navigateByUrl('/dashboard', { replaceUrl: true });
      }
    } catch {
      // The form stays visible when there is no session.
    } finally {
      this.checkingSession.set(false);
    }
  }

  async login(): Promise<void> {
    if (this.pending() || this.checkingSession() || this.session()) return;

    this.pending.set(true);
    this.error.set('');
    this.registered.set(false);
    try {
      const session = await firstValueFrom(this.accountApi.login({
        email: this.email,
        password: this.password,
      }));
      this.password = '';
      if (!session.mustChangePassword) {
        void this.router.navigateByUrl('/dashboard', { info: SIGNED_IN });
      }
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

  protected async changeTemporaryPassword(): Promise<void> {
    if (this.changingPassword() || !this.session()?.mustChangePassword) return;

    this.passwordChangeError.set('');
    if (this.newPassword.length < 8) {
      this.passwordChangeError.set('Le mot de passe doit contenir au moins 8 caractères.');
      return;
    }
    if (this.newPassword !== this.confirmNewPassword) {
      this.passwordChangeError.set('Les deux mots de passe ne correspondent pas.');
      return;
    }

    this.changingPassword.set(true);
    try {
      await firstValueFrom(this.accountApi.changeTemporaryPassword(this.newPassword));
      this.newPassword = '';
      this.confirmNewPassword = '';
      this.ui.afficher('Votre mot de passe a été modifié. Vous pouvez maintenant utiliser votre compte.');
      void this.router.navigateByUrl('/dashboard', { info: SIGNED_IN });
    } catch (error) {
      this.passwordChangeError.set(
        error instanceof HttpErrorResponse && error.status === 400
          ? error.error?.errors?.newPassword?.[0] ?? 'Le nouveau mot de passe est invalide.'
          : 'Le changement de mot de passe a échoué. Réessayez dans un instant.',
      );
    } finally {
      this.changingPassword.set(false);
    }
  }
}