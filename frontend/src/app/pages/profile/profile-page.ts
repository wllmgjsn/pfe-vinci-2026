import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  Component,
  ElementRef,
  inject,
  Injector,
  OnInit,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { AccountApi, AccountProfile } from '../../core/account-api.service';
import { ClientApi } from '../../core/client-api.service';
import { Ui } from '../../core/ui.service';
import { PersonalSubscriptions } from '../personal-subscriptions/personal-subscriptions';

type EditableField = 'firstName' | 'lastName' | 'birthDate' | 'phoneNumber' | 'address';
type Draft = Record<EditableField, string> & Record<string, string>;
/** The user's own profile or a client profile whose email may be absent. */
type Profile = Omit<AccountProfile, 'email'> & { email: string | null };

interface Field {
  key: EditableField | 'email' | 'createdAt';
  label: string;
  empty: string;
  inputType?: 'text' | 'date' | 'tel';
  isDate?: boolean;
  wide?: boolean;
  maxLength?: number;
}

/** Fields without an inputType are read-only. */
const FIELDS: Field[] = [
  { key: 'firstName', label: 'Prénom', empty: 'Non communiqué', inputType: 'text', maxLength: 50 },
  { key: 'lastName', label: 'Nom', empty: 'Non communiqué', inputType: 'text', maxLength: 50 },
  { key: 'birthDate', label: 'Date de naissance', empty: 'Non communiqué', inputType: 'date', isDate: true },
  { key: 'email', label: 'Adresse e-mail', empty: 'Non communiqué', wide: true },
  { key: 'phoneNumber', label: 'Téléphone', empty: 'Non communiqué', inputType: 'tel', maxLength: 20 },
  { key: 'address', label: 'Adresse', empty: 'Non communiqué', inputType: 'text', wide: true, maxLength: 255 },
  { key: 'createdAt', label: 'Membre depuis', empty: '', isDate: true },
];

/**
 * UC35: view and edit the signed-in user's profile.
 * On /clients/:id, the same page shows a client profile and lets admins edit it.
 * Students have read-only access.
 */
@Component({
  imports: [DatePipe, FormsModule, PersonalSubscriptions, RouterLink],
  templateUrl: './profile-page.html',
  styleUrl: './profile-page.css',
  host: { class: 'account-card' },
})
export class ProfilePage implements OnInit {
  private readonly accountApi = inject(AccountApi);
  private readonly clientApi = inject(ClientApi);
  private readonly ui = inject(Ui);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly host: ElementRef<HTMLElement> = inject(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly session = this.accountApi.current;
  protected readonly fields = FIELDS;
  /** Null means the signed-in user's own profile. */
  protected readonly clientId = this.route.snapshot.paramMap.has('id')
    ? Number(this.route.snapshot.paramMap.get('id'))
    : null;
  protected readonly profile = signal<Profile | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly saving = signal(false);
  protected readonly deleting = signal(false);
  protected readonly anonymizationErrors = signal<string[]>([]);
  protected readonly saved = signal(false);
  protected readonly saveErrors = signal<string[]>([]);
  protected readonly editing = signal<ReadonlySet<string>>(new Set());
  protected draft: Draft = this.toDraft(null);

  ngOnInit(): void {
    const request: Observable<Profile> = this.clientId === null
      ? this.accountApi.profile()
      : this.clientApi.get(this.clientId);
    request.subscribe({
      next: (profile) => {
        this.profile.set(profile);
        this.draft = this.toDraft(profile);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.loading.set(false);
        if (error.status === 401) {
          void this.router.navigateByUrl('/connexion');
        } else if (this.clientId === null) {
          this.error.set('Impossible de charger votre profil. Réessayez dans un instant.');
        } else {
          this.error.set(error.status === 404
            ? 'Ce client n’existe pas.'
            : 'Impossible de charger ce profil. Réessayez dans un instant.');
        }
      },
    });
  }

  /** The backend restricts client profile updates to admins. */
  protected canEdit(): boolean {
    return this.clientId === null || this.session()?.role === 'Admin';
  }

  protected canAnonymize(): boolean {
    return this.clientId !== null
      && this.session()?.role === 'Admin'
      && this.profile() !== null;
  }

  protected async anonymizeClient(): Promise<void> {
    const clientId = this.clientId;
    if (clientId === null || !this.canAnonymize() || this.deleting()) return;

    const confirmed = await this.ui.confirmer(
      'Supprimer ce client et anonymiser ses données personnelles ? Cette action est irréversible.',
      true,
    );
    if (!confirmed) return;

    this.deleting.set(true);
    this.anonymizationErrors.set([]);
    this.clientApi.anonymize(clientId).subscribe({
      next: () => {
        this.ui.afficher('Le client a été désactivé et ses données personnelles anonymisées.');
        void this.router.navigateByUrl('/search-client');
      },
      error: (error: HttpErrorResponse) => {
        this.deleting.set(false);
        if (error.status === 401) {
          void this.router.navigateByUrl('/connexion');
          return;
        }

        const body = error.error as {
          blockers?: { code: string; count: number }[];
        } | null;
        const blockers = body?.blockers ?? [];
        if (error.status === 409 && blockers.length > 0) {
          this.anonymizationErrors.set(blockers.map(({ code, count }) =>
            this.anonymizationBlockerMessage(code, count)));
          return;
        }

        this.anonymizationErrors.set([
          error.status === 409
            ? 'Ce client a déjà été anonymisé.'
            : 'La suppression a échoué. Réessayez dans un instant.'
        ]);
      },
    });
  }

  /** Shows the draft value for editable fields and the profile value otherwise. */
  protected value(profile: Profile, field: Field): string {
    return field.inputType
      ? this.draft[field.key as EditableField]
      : (profile[field.key as 'email' | 'createdAt'] ?? '');
  }

  /** Toggles a field and moves the cursor into it when opened. */
  protected toggle(key: string): void {
    const opening = !this.editing().has(key);
    this.editing.update((current) => {
      const next = new Set(current);
      if (!next.delete(key)) next.add(key);
      return next;
    });
    if (opening) {
      // The input is added to the DOM on the next render.
      afterNextRender(
        () => this.host.nativeElement.querySelector<HTMLInputElement>(`input[aria-labelledby="label-${key}"]`)?.focus(),
        { injector: this.injector },
      );
    }
  }

  /** True once any field differs from the value returned by the backend. */
  protected hasChanges(): boolean {
    const original = this.toDraft(this.profile());
    return (Object.keys(original) as EditableField[]).some(
      (key) => this.draft[key].trim() !== original[key],
    );
  }

  protected save(): void {
    if (!this.canEdit() || this.saving() || !this.hasChanges()) return;

    this.saving.set(true);
    this.saved.set(false);
    this.saveErrors.set([]);

    const { firstName, lastName, birthDate, phoneNumber, address } = this.draft;
    const changes = {
      firstName,
      lastName,
      // The backend expects null for a missing date rather than an empty string.
      birthDate: birthDate || null,
      phoneNumber,
      address,
    };
    const request: Observable<Profile> = this.clientId === null
      ? this.accountApi.updateProfile(changes)
      : this.clientApi.update(this.clientId, changes);
    request
      .subscribe({
        next: (profile) => {
          this.profile.set(profile);
          this.draft = this.toDraft(profile);
          this.editing.set(new Set());
          this.saving.set(false);
          this.saved.set(true);
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          if (error.status === 401) {
            void this.router.navigateByUrl('/connexion');
            return;
          }
          const errors: Record<string, string[]> | undefined = error.error?.errors;
          this.saveErrors.set(
            error.status === 400 && errors
              ? Object.values(errors).flat()
              : ['La sauvegarde a échoué. Réessayez dans un instant.'],
          );
        },
      });
  }

  private toDraft(profile: Profile | null): Draft {
    return {
      firstName: profile?.firstName ?? '',
      lastName: profile?.lastName ?? '',
      birthDate: profile?.birthDate ?? '',
      phoneNumber: profile?.phoneNumber ?? '',
      address: profile?.address ?? '',
    };
  }

  private anonymizationBlockerMessage(code: string, count: number): string {
    const quantity = count === 1 ? '1 élément' : `${count} éléments`;
    switch (code) {
      case 'future_reservations':
        return `${quantity} : réservation(s) future(s) à traiter avant l’anonymisation.`;
      case 'justificatifs':
        return `${quantity} : justificatif(s) à traiter avant l’anonymisation.`;
      case 'identifying_notifications':
        return `${quantity} : notification(s) identifiante(s) à traiter avant l’anonymisation.`;
      default:
        return `${quantity} à traiter avant l’anonymisation.`;
    }
  }
}
