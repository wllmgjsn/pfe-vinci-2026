import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AccountApi } from '../core/account-api.service';

type Field = 'firstName' | 'lastName' | 'birthDate' | 'address' | 'email' | 'phoneNumber' | 'password';
type FieldErrors = Partial<Record<Field, string>>;

const FIELDS: readonly Field[] = ['firstName', 'lastName', 'birthDate', 'address', 'email', 'phoneNumber', 'password'];
const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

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
  /** Error shown under each field, in the same words as the backend. */
  protected readonly fieldErrors = signal<FieldErrors>({});
  /** Error that does not concern one field, such as an unreachable server. */
  protected readonly message = signal('');

  protected register(): void {
    if (this.pending()) return;

    this.message.set('');
    const errors = this.validate();
    this.fieldErrors.set(errors);
    if (Object.keys(errors).length > 0) return;

    this.pending.set(true);
    // An empty date is sent as null: an empty string cannot be read as a date by the backend.
    const request = { ...this.profile, birthDate: this.profile.birthDate || null };
    this.accountApi.register(request).subscribe({
      next: () => {
        // The new client signs in with the email they just used.
        void this.router.navigate(['/connexion'], {
          state: { registeredEmail: this.profile.email.trim() },
        });
      },
      error: (error: HttpErrorResponse) => {
        this.showServerError(error);
        this.pending.set(false);
      },
    });
  }

  /** Hides a field's error as soon as the client changes it. */
  protected clearError(field: Field): void {
    if (!this.fieldErrors()[field]) return;
    this.fieldErrors.update((errors) => {
      const remaining = { ...errors };
      delete remaining[field];
      return remaining;
    });
  }

  // Same rules as the backend, so that most mistakes are shown without a request.
  private validate(): FieldErrors {
    const errors: FieldErrors = {};
    const { firstName, lastName, birthDate, address, email, password } = this.profile;

    if (!firstName.trim()) errors.firstName = 'Le prénom est obligatoire.';
    if (!lastName.trim()) errors.lastName = 'Le nom est obligatoire.';
    if (!birthDate || birthDate > todayKey()) errors.birthDate = 'Une date de naissance valide est obligatoire.';
    if (!address.trim()) errors.address = 'L’adresse est obligatoire.';
    if (!EMAIL_PATTERN.test(email.trim())) errors.email = 'Une adresse e-mail valide est obligatoire.';
    if (!password.trim() || password.length < 8) errors.password = 'Le mot de passe doit contenir au moins 8 caractères.';

    return errors;
  }

  private showServerError(error: HttpErrorResponse): void {
    if (error.status === 409) {
      this.fieldErrors.set({ email: error.error?.error ?? 'Cette adresse e-mail est déjà utilisée.' });
      return;
    }

    const serverErrors: Record<string, string[] | undefined> = error.error?.errors ?? {};
    const errors: FieldErrors = {};
    for (const field of FIELDS) {
      const messages = serverErrors[field];
      if (messages?.length) errors[field] = messages[0];
    }

    if (Object.keys(errors).length > 0) {
      this.fieldErrors.set(errors);
      return;
    }

    this.message.set(error.status === 0
      ? 'Impossible de joindre le serveur. Vérifiez que le backend est démarré.'
      : 'La création du compte a échoué. Réessayez dans un instant.');
  }
}

/** Today's date as yyyy-mm-dd, the format of a date input. */
function todayKey(): string {
  const now = new Date();
  const month = String(now.getMonth() + 1).padStart(2, '0');
  const day = String(now.getDate()).padStart(2, '0');
  return `${now.getFullYear()}-${month}-${day}`;
}