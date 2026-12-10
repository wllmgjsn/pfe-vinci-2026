import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { ClientApi } from '../core/client-api.service';

type Field = 'firstName' | 'lastName' | 'birthDate' | 'address' | 'email' | 'phoneNumber';
type FieldErrors = Partial<Record<Field, string>>;

const FIELDS: readonly Field[] = ['firstName', 'lastName', 'birthDate', 'address', 'email', 'phoneNumber'];
const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const CONTACT_REQUIRED = 'Renseignez une adresse e-mail ou un numéro de téléphone.';

const emptyProfile = () => ({
  firstName: '',
  lastName: '',
  email: '',
  phoneNumber: '',
  birthDate: '',
  address: '',
});

@Component({
  imports: [FormsModule],
  templateUrl: './create-profile.html',
  host: { class: 'account-card' },
})
export class UserProfileCreationForm {
  private readonly clientApi = inject(ClientApi);
  private readonly router = inject(Router);

  protected profile = emptyProfile();
  protected readonly pending = signal(false);
  /** Error shown under each field, in the same words as the backend. */
  protected readonly fieldErrors = signal<FieldErrors>({});
  /** Result or error that does not concern one field. */
  protected readonly message = signal('');
  protected readonly isError = signal(false);

  protected create(): void {
    if (this.pending()) return;

    this.message.set('');
    const errors = this.validate();
    this.fieldErrors.set(errors);
    if (Object.keys(errors).length > 0) return;

    this.pending.set(true);
    const request = {
      ...this.profile,
      email: this.profile.email.trim() || null,
      phoneNumber: this.profile.phoneNumber.trim(),
      birthDate: this.profile.birthDate || null,
    };
    this.clientApi.createProfile(request).subscribe({
      next: (response) => {
        const client = response.body!;
        this.message.set(response.status === 201
          ? `Profil de ${client.firstName} ${client.lastName} créé.`
          : `Cet e-mail existe déjà : il s’agit de ${client.firstName} ${client.lastName}.`);
        this.isError.set(false);
        this.pending.set(false);
        if (response.status === 201) {
          this.profile = emptyProfile();
          void this.router.navigateByUrl(`/clients/${client.id}`);
        }
      },
      error: (error: HttpErrorResponse) => {
        this.showServerError(error);
        this.pending.set(false);
      },
    });
  }

  /** Hides a field's error as soon as the staff member changes it. */
  protected clearError(field: Field): void {
    const errors = this.fieldErrors();
    // Either contact field can solve the "email or phone" error.
    const contactError = field === 'email' && errors.phoneNumber === CONTACT_REQUIRED;
    if (!errors[field] && !contactError) return;

    this.fieldErrors.update((current) => {
      const remaining = { ...current };
      delete remaining[field];
      if (contactError) delete remaining.phoneNumber;
      return remaining;
    });
  }

  // Same rules as the backend, so that most mistakes are shown without a request.
  private validate(): FieldErrors {
    const errors: FieldErrors = {};
    const { firstName, lastName, birthDate, email, phoneNumber } = this.profile;

    if (!firstName.trim()) errors.firstName = 'Le prénom est obligatoire.';
    if (!lastName.trim()) errors.lastName = 'Le nom est obligatoire.';
    if (birthDate && birthDate > todayKey()) errors.birthDate = 'La date de naissance ne peut pas être dans le futur.';
    if (email.trim() && !EMAIL_PATTERN.test(email.trim())) {
      errors.email = 'Une adresse e-mail valide est obligatoire.';
    }
    if (!email.trim() && !phoneNumber.trim()) errors.phoneNumber = CONTACT_REQUIRED;

    return errors;
  }

  private showServerError(error: HttpErrorResponse): void {
    this.isError.set(true);
    if (error.status === 401 || error.status === 403) {
      this.message.set('Connectez-vous avec un compte de l’équipe.');
      return;
    }

    if (error.status === 409) {
      this.fieldErrors.set({ email: error.error?.error ?? 'Cette adresse e-mail ne peut pas être utilisée.' });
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
      : 'La création du profil a échoué. Réessayez dans un instant.');
  }
}

/** Today's date as yyyy-mm-dd, the format of a date input. */
function todayKey(): string {
  const now = new Date();
  const month = String(now.getMonth() + 1).padStart(2, '0');
  const day = String(now.getDate()).padStart(2, '0');
  return `${now.getFullYear()}-${month}-${day}`;
}