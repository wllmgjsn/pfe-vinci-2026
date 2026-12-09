import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ClientApi } from '../core/client-api.service';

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

  protected profile = emptyProfile();
  protected readonly pending = signal(false);
  protected readonly message = signal('');
  protected readonly isError = signal(false);

  protected hasContact(): boolean {
    return !!(this.profile.email.trim() || this.profile.phoneNumber.trim());
  }

  protected create(): void {
    if (this.pending() || !this.hasContact()) return;

    this.pending.set(true);
    this.message.set('');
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
        if (response.status === 201) this.profile = emptyProfile();
      },
      error: (error: HttpErrorResponse) => {
        const validationMessages = Object.values(error.error?.errors ?? {}).flat();
        this.message.set(error.status === 401 || error.status === 403
          ? 'Connectez-vous avec un compte de l’équipe.'
          : error.error?.error ?? validationMessages[0] ?? 'La création du profil a échoué.');
        this.isError.set(true);
        this.pending.set(false);
      },
    });
  }
}
