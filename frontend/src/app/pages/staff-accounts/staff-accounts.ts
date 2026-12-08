import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AccountApi } from '../../core/account-api.service';
import { StaffAccount, StaffAccountApi, StaffAccountRole } from '../../core/staff-account-api.service';
import { Ui } from '../../core/ui.service';

interface ApiProblem {
  error?: unknown;
  errors?: unknown;
}

@Component({
  imports: [DatePipe, FormsModule],
  templateUrl: './staff-accounts.html',
  styleUrl: './staff-accounts.css',
})
export class StaffAccounts implements OnInit {
  private readonly accountApi = inject(StaffAccountApi);
  private readonly ui = inject(Ui);

  protected readonly session = inject(AccountApi).current;
  protected firstName = '';
  protected lastName = '';
  protected email = '';
  protected role: StaffAccountRole = 'Student';
  protected readonly accounts = signal<StaffAccount[]>([]);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly changingStatusId = signal<number | null>(null);
  protected readonly temporaryPassword = signal('');
  protected readonly fieldErrors = signal<Record<string, string>>({});
  protected readonly error = signal('');

  ngOnInit(): void {
    this.loadAccounts();
  }

  protected loadAccounts(): void {
    this.loading.set(true);
    this.error.set('');
    this.accountApi.list().subscribe({
      next: (accounts) => {
        this.accounts.set(accounts);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.error.set(this.errorMessage(error, 'La liste des comptes n’a pas pu être chargée.'));
        this.loading.set(false);
      },
    });
  }

  protected createAccount(): void {
    if (this.saving()) return;

    this.saving.set(true);
    this.error.set('');
    this.fieldErrors.set({});
    this.temporaryPassword.set('');

    this.accountApi.create({
      firstName: this.firstName,
      lastName: this.lastName,
      email: this.email,
      role: this.role,
    }).subscribe({
      next: ({ account, temporaryPassword }) => {
        this.accounts.update((accounts) => [...accounts, account]
          .sort((a, b) => a.lastName.localeCompare(b.lastName, 'fr')));
        this.temporaryPassword.set(temporaryPassword);
        this.firstName = '';
        this.lastName = '';
        this.email = '';
        this.role = 'Student';
        this.saving.set(false);
        this.ui.afficher('Compte créé. Le mot de passe temporaire est affiché ci-dessous.');
      },
      error: (error: unknown) => {
        this.error.set(this.errorMessage(error, 'La création du compte a échoué.'));
        this.saving.set(false);
      },
    });
  }

  protected async toggleStatus(account: StaffAccount): Promise<void> {
    if (this.changingStatusId() !== null) return;

    const isActive = !account.isActive;
    const action = isActive ? 'réactiver' : 'désactiver';
    const confirmed = await this.ui.confirmer(
      `Veux-tu vraiment ${action} le compte de ${account.firstName} ${account.lastName} ?`,
      !isActive,
    );
    if (!confirmed) return;

    this.changingStatusId.set(account.id);
    this.error.set('');
    this.accountApi.updateStatus(account.id, isActive).subscribe({
      next: () => {
        this.accounts.update((accounts) => accounts.map((current) =>
          current.id === account.id ? { ...current, isActive } : current,
        ));
        this.changingStatusId.set(null);
        this.ui.afficher(`Compte ${isActive ? 'réactivé' : 'désactivé'}.`);
      },
      error: (error: unknown) => {
        this.error.set(this.errorMessage(error, `La modification du compte a échoué.`));
        this.changingStatusId.set(null);
      },
    });
  }

  protected forgetTemporaryPassword(): void {
    this.temporaryPassword.set('');
  }

  protected accountRoleLabel(role: StaffAccountRole): string {
    return role === 'Admin' ? 'Admin' : 'Student';
  }

  private errorMessage(error: unknown, fallback: string): string {
    if (!(error instanceof HttpErrorResponse)) return fallback;

    const body = this.problemBody(error.error);
    if (error.status === 409 && typeof body?.error === 'string') {
      return body.error;
    }

    if (error.status === 400 && this.isFieldErrorMap(body?.errors)) {
      const fieldErrors = Object.fromEntries(
        Object.entries(body.errors).map(([field, messages]) => [
          field,
          messages.filter((message): message is string => typeof message === 'string').join(' '),
        ]),
      );
      this.fieldErrors.set(fieldErrors);
      return 'Vérifie les informations du formulaire.';
    }

    return error.status === 401 || error.status === 403
      ? 'Tu n’es pas autorisé à gérer ces comptes.'
      : fallback;
  }

  private problemBody(value: unknown): ApiProblem | null {
    return typeof value === 'object' && value !== null ? value as ApiProblem : null;
  }

  private isFieldErrorMap(value: unknown): value is Record<string, string[]> {
    return typeof value === 'object' && value !== null
      && Object.values(value).every((messages) =>
        Array.isArray(messages) && messages.every((message) => typeof message === 'string'),
      );
  }
}
