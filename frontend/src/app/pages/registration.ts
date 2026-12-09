import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AccountApi } from '../core/account-api.service';

@Component({
  imports: [FormsModule],
  templateUrl: './registration.html',
  host: { class: 'account-card' },
})
export class Registration {
  private readonly accountApi = inject(AccountApi);
  private readonly router = inject(Router);

  protected profile = {
    firstName: '',
    lastName: '',
    email: '',
    phoneNumber: '',
    birthDate: '',
    address: '',
    password: '',
  };
  protected readonly pending = signal(false);
  protected readonly message = signal('');
  protected readonly isError = signal(false);

  protected register(): void {
    if (this.pending()) return;

    this.pending.set(true);
    this.message.set('');
    this.accountApi.register(this.profile).subscribe({
      next: () => {
        // The new client signs in with the email they just used.
        void this.router.navigate(['/connexion'], {
          state: { registeredEmail: this.profile.email.trim() },
        });
      },
      error: (error: HttpErrorResponse) => {
        const validationMessages = Object.values(error.error?.errors ?? {}).flat();
        this.message.set(error.error?.error
          ?? validationMessages[0]
          ?? error.error?.detail
          ?? 'La création du compte a échoué. Vérifiez que le backend et la base sont démarrés.');
        this.isError.set(true);
        this.pending.set(false);
      },
    });
  }
}