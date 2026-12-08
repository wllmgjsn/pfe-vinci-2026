import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AccountApi } from '../core/account-api.service';

@Component({
  imports: [FormsModule, RouterLink],
  templateUrl: './reset-password.html',
  host: { class: 'account-card' },
})
export class ResetPassword implements OnInit {
  private readonly accountApi = inject(AccountApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected password = '';
  protected confirmPassword = '';
  protected readonly token = signal('');
  protected readonly invalidLink = signal(false);
  protected readonly pending = signal(false);
  protected readonly completed = signal(false);
  protected readonly error = signal('');

  ngOnInit(): void {
    const fragment = this.route.snapshot.fragment ?? '';
    const token = new URLSearchParams(fragment).get('token');
    if (!token) {
      this.invalidLink.set(true);
    } else {
      this.token.set(token);
      const cleanUrl = this.router.parseUrl(this.router.url.split('#', 1)[0]);
      void this.router.navigateByUrl(cleanUrl, { replaceUrl: true });
    }
  }

  protected resetPassword(): void {
    if (this.pending() || !this.token() || this.invalidLink()) return;

    this.error.set('');
    if (this.password.length < 8) {
      this.error.set('Le mot de passe doit contenir au moins 8 caractères.');
      return;
    }
    if (this.password !== this.confirmPassword) {
      this.error.set('Les mots de passe ne correspondent pas.');
      return;
    }

    this.pending.set(true);
    this.accountApi.confirmPasswordReset({
      token: this.token(),
      password: this.password,
      confirmPassword: this.confirmPassword,
    }).subscribe({
      next: () => {
        this.completed.set(true);
        this.password = '';
        this.confirmPassword = '';
        this.pending.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.invalidLink.set(error.status === 400);
        this.error.set(
          error.status === 400
            ? 'Ce lien est invalide ou a expiré. Demandez-en un nouveau.'
            : 'La réinitialisation a échoué. Réessayez dans un instant.',
        );
        this.pending.set(false);
      },
    });
  }
}
