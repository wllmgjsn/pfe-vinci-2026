import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { FormsModule, NgForm } from '@angular/forms';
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
  protected readonly step = signal<1 | 2>(1);
  protected readonly accounts = signal<StaffAccount[]>([]);
  protected readonly accountsLoaded = signal(false);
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
        this.accountsLoaded.set(true);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.error.set(this.errorMessage(error, 'La liste des comptes n’a pas pu être chargée.'));
        this.loading.set(false);
      },
    });
  }

  protected createAccount(): void {
    if (this.saving() || this.step() !== 2) return;
    if (!this.emailMatchesFormat()) {
      this.fieldErrors.update((errors) => ({
        ...errors,
        email: this.emailFormatMessage(),
      }));
      return;
    }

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
        this.step.set(1);
        this.emailIdentity = '';
        this.saving.set(false);
        this.ui.afficher('Compte créé. Le mot de passe temporaire est affiché ci-dessous.');
      },
      error: (error: unknown) => {
        const message = this.errorMessage(error, 'La création du compte a échoué.');
        if (error instanceof HttpErrorResponse && error.status === 409) {
          this.fieldErrors.update((errors) => ({
            ...errors,
            email: `${message} Veuillez en saisir une autre, conforme au format demandé, pour continuer.`,
          }));
          this.error.set('');
        } else {
          this.error.set(message);
        }
        this.saving.set(false);
      },
    });
  }

  protected continueToEmail(form: NgForm): void {
    if (form.invalid) {
      form.control.markAllAsTouched();
      return;
    }

    this.error.set('');
    this.fieldErrors.set({});
    const identity = this.emailIdentityForCurrentForm();
    if (!identity) {
      this.fieldErrors.set({
        firstName: 'Le prénom doit contenir au moins une lettre ou un chiffre.',
        lastName: 'Le nom doit contenir au moins une lettre ou un chiffre.',
      });
      return;
    }

    if (identity !== this.emailIdentity || !this.email) {
      this.email = this.availableEmailSuggestion();
      this.emailIdentity = identity;
    }
    this.step.set(2);
  }

  protected submitAccountForm(form: NgForm): void {
    if (this.step() === 1) {
      this.continueToEmail(form);
    } else {
      this.createAccount();
    }
  }

  protected backToDetails(): void {
    this.step.set(1);
    this.error.set('');
    this.fieldErrors.set({});
  }

  protected identityChanged(): void {
    this.error.set('');
    this.fieldErrors.set({});
  }

  protected emailChanged(): void {
    this.error.set('');
    const errors = { ...this.fieldErrors() };
    delete errors['email'];
    this.fieldErrors.set(errors);
  }

  protected emailMatchesFormat(): boolean {
    const identity = this.emailIdentityForCurrentForm();
    if (!identity) return false;

    const [localPart, domain] = identity.split('@');
    const pattern = new RegExp(
      `^${this.escapeRegExp(localPart)}(?:[2-9]|[1-9][0-9]+)?@${this.escapeRegExp(domain)}$`,
      'i',
    );
    return pattern.test(this.email.trim());
  }

  protected emailFormatMessage(): string {
    const identity = this.emailIdentityForCurrentForm();
    if (!identity) {
      return 'Le prénom et le nom doivent contenir des lettres ou des chiffres.';
    }

    return `Utilisez le format ${identity}. Un numéro peut être ajouté en cas de doublon.`;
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

  private emailIdentity = '';

  private emailIdentityForCurrentForm(): string {
    const firstName = this.normalizeEmailPart(this.firstName);
    const lastName = this.normalizeEmailPart(this.lastName);
    if (!firstName || !lastName) return '';

    const domain = this.role === 'Admin' ? 'admin.kineline.be' : 'student.kineline.be';
    return `${firstName}.${lastName}@${domain}`;
  }

  private availableEmailSuggestion(): string {
    const baseEmail = this.emailIdentityForCurrentForm();
    const [localPart, domain] = baseEmail.split('@');
    const existing = new Set(this.accounts().map((account) => account.email.toLowerCase()));
    if (!existing.has(baseEmail)) return baseEmail;

    let suffix = 2;
    while (existing.has(`${localPart}${suffix}@${domain}`)) {
      suffix++;
    }
    return `${localPart}${suffix}@${domain}`;
  }

  private normalizeEmailPart(value: string): string {
    return value
      .normalize('NFD')
      .replace(/[\u0300-\u036f]/g, '')
      .toLowerCase()
      .replace(/[^a-z0-9]+/g, '-')
      .replace(/^-|-$/g, '');
  }

  private escapeRegExp(value: string): string {
    return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  }

  protected accountRoleLabel(role: StaffAccountRole): string {
    return role === 'Admin' ? 'Admin' : 'Étudiant';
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
