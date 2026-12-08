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
import { PersonalSubscriptions } from '../personal-subscriptions/personal-subscriptions';

type EditableField = 'firstName' | 'lastName' | 'birthDate' | 'phoneNumber' | 'address';
type Draft = Record<EditableField, string> & Record<string, string>;
/** Son propre profil, ou la fiche d'un client dont l'e-mail peut manquer. */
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

/** Les champs sans inputType ne sont pas modifiables. */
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
 * UC35 : consultation et modification du profil de l'utilisateur connecté.
 * Sur /clients/:id, la même page montre le profil d'un client : modifiable par un admin,
 * en lecture seule pour un étudiant.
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
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly host: ElementRef<HTMLElement> = inject(ElementRef);
  private readonly injector = inject(Injector);

  protected readonly session = this.accountApi.current;
  protected readonly fields = FIELDS;
  /** null : son propre profil. */
  protected readonly clientId = this.route.snapshot.paramMap.has('id')
    ? Number(this.route.snapshot.paramMap.get('id'))
    : null;
  protected readonly profile = signal<Profile | null>(null);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly saving = signal(false);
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

  /** Le backend refuse de toute façon la modification d'un client par un non-admin. */
  protected canEdit(): boolean {
    return this.clientId === null || this.session()?.role === 'Admin';
  }

  /** Valeur affichée : le brouillon pour les champs modifiables, sinon la valeur du profil. */
  protected value(profile: Profile, field: Field): string {
    return field.inputType
      ? this.draft[field.key as EditableField]
      : (profile[field.key as 'email' | 'createdAt'] ?? '');
  }

  /** Ouvre ou referme un champ ; à l'ouverture, le curseur est placé dedans. */
  protected toggle(key: string): void {
    const opening = !this.editing().has(key);
    this.editing.update((current) => {
      const next = new Set(current);
      if (!next.delete(key)) next.add(key);
      return next;
    });
    if (opening) {
      // La saisie n'existe dans la page qu'après le prochain rendu.
      afterNextRender(
        () => this.host.nativeElement.querySelector<HTMLInputElement>(`input[aria-labelledby="label-${key}"]`)?.focus(),
        { injector: this.injector },
      );
    }
  }

  /** Vrai dès qu'un champ diffère de ce que le backend a renvoyé. */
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
      // Le backend attend null, et non une chaîne vide, pour une date absente.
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
}
