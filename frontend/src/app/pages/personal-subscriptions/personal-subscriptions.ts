import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  ElementRef,
  inject,
  input,
  OnInit,
  signal,
  ViewChild,
} from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AccountApi } from '../../core/account-api.service';
import {
  Subscription,
  SubscriptionApi,
  SubscriptionStatus,
} from '../../core/subscription-api.service';

const brusselsTime = new Intl.DateTimeFormat('fr-BE', {
  timeZone: 'Europe/Brussels',
  hour: '2-digit',
  minute: '2-digit',
});

/** UC27: current subscriptions for the signed-in client or the client whom staff are viewing. */
@Component({
  selector: 'app-personal-subscriptions',
  imports: [DatePipe],
  templateUrl: './personal-subscriptions.html',
  styleUrl: './personal-subscriptions.css',
})
export class PersonalSubscriptions implements OnInit {
  private readonly accountApi = inject(AccountApi);
  private readonly subscriptionApi = inject(SubscriptionApi);
  @ViewChild('manageDialog') private manageDialog?: ElementRef<HTMLDialogElement>;
  @ViewChild('extensionDialog') private extensionDialog?: ElementRef<HTMLDialogElement>;

  /** A null value means the signed-in client. */
  readonly clientId = input<number | null>(null);

  protected readonly subscriptions = signal<Subscription[]>([]);
  protected readonly packs = computed(() =>
    this.subscriptions().filter((subscription) => subscription.validityDuration !== 0),
  );
  protected readonly oneOffs = computed(() =>
    this.subscriptions().filter((subscription) => subscription.validityDuration === 0),
  );
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly isAdmin = computed(() =>
    this.clientId() !== null && this.accountApi.current()?.role === 'Admin',
  );
  protected readonly management = signal<{ subscription: Subscription; remove: boolean } | null>(null);
  protected readonly managing = signal(false);
  protected readonly managementError = signal('');
  protected readonly managementNotice = signal('');
  protected readonly selectedExtension = signal<Subscription | null>(null);
  protected readonly newEndDate = signal('');
  protected readonly extensionReason = signal('');
  protected readonly extensionSaving = signal(false);
  protected readonly extensionError = signal('');
  protected readonly extensionNotice = signal('');
  protected readonly minimumEndDate = computed(() => {
    const endDate = this.selectedExtension()?.endDate;
    return endDate ? new Date(Date.parse(`${endDate}T00:00:00Z`) + 86_400_000).toISOString().slice(0, 10) : '';
  });
  protected readonly statusLabels: Record<SubscriptionStatus, string> = {
    Active: 'Actif',
    PendingPayment: 'En attente de paiement',
    Inactive: 'Non actif',
    Expired: 'Expiré',
    Refunded: 'Remboursé',
  };

  protected startTime(startsAt: string): string {
    return brusselsTime.format(new Date(startsAt));
  }

  protected activityLabel(subscription: Subscription): string {
    const activities = subscription.activityBalances?.map((balance) => balance.activityType);
    return activities && activities.length > 1
      ? activities.join(' + ')
      : subscription.activityType;
  }

  protected isMixed(subscription: Subscription): boolean {
    return (subscription.activityBalances?.length ?? 0) > 1;
  }

  protected activityBalances(subscription: Subscription) {
    return subscription.activityBalances ?? [];
  }

  protected usedSessions(balance: { sessionCount: number; remainingSessions: number }): number {
    return balance.sessionCount - balance.remainingSessions;
  }

  async ngOnInit(): Promise<void> {
    const clientId = this.clientId();
    const request = clientId === null
      ? this.subscriptionApi.getMine()
      : this.subscriptionApi.getForClient(clientId);
    try {
      this.subscriptions.set(await firstValueFrom(request));
    } catch {
      this.error.set('Impossible de charger les abonnements. Réessayez dans un instant.');
    } finally {
      this.loading.set(false);
    }
  }

  protected openManageDialog(subscription: Subscription, remove: boolean): void {
    if (!this.isAdmin() || (!remove && subscription.validityDuration === 0)) return;
    this.management.set({ subscription, remove });
    this.managementError.set('');
    this.managementNotice.set('');
    this.extensionNotice.set('');
    this.manageDialog?.nativeElement.showModal();
  }

  protected closeManageDialog(): void {
    if (!this.managing()) this.manageDialog?.nativeElement.close();
  }

  protected resetManagement(): void {
    this.management.set(null);
  }

  protected async saveManagement(event: SubmitEvent): Promise<void> {
    event.preventDefault();
    const action = this.management();
    const clientId = this.clientId();
    if (!action || clientId === null || !this.isAdmin() || this.managing()) return;
    const fields = new FormData(event.currentTarget as HTMLFormElement);
    const reason = String(fields.get('reason') ?? '').trim();
    const balances = this.activityBalances(action.subscription);
    const primaryBalance = balances.find(
      (balance) => balance.activityType === action.subscription.activityType,
    );
    const secondaryBalance = balances.find(
      (balance) => balance.activityType !== action.subscription.activityType,
    );
    const primaryUsed = primaryBalance && secondaryBalance
      ? Number(fields.get(`sessionsUsed-${primaryBalance.activityType}`))
      : Number(fields.get('sessionsUsed'));
    const secondarySessionsUsed = secondaryBalance
      ? Number(fields.get(`sessionsUsed-${secondaryBalance.activityType}`))
      : null;
    const sessionsUsed = primaryUsed + (secondarySessionsUsed ?? 0);

    this.managing.set(true);
    this.managementError.set('');
    try {
      await firstValueFrom(action.remove
        ? this.subscriptionApi.removeForClient(clientId, action.subscription.id, reason)
        : this.subscriptionApi.updateForClient(clientId, action.subscription.id, {
          sessionsUsed,
          secondarySessionsUsed,
          startDate: String(fields.get('startDate') ?? '') || null,
          endDate: String(fields.get('endDate') ?? '') || null,
          reason,
        }));
      this.manageDialog?.nativeElement.close();
      if (action.remove) {
        this.subscriptions.update((items) => items.filter((item) => item.id !== action.subscription.id));
        this.managementNotice.set('Abonnement supprimé.');
      } else {
        this.managementNotice.set('Abonnement modifié.');
        try {
          this.subscriptions.set(await firstValueFrom(this.subscriptionApi.getForClient(clientId)));
        } catch {
          this.managementNotice.set('Abonnement modifié. Rechargez la page pour afficher les nouvelles valeurs.');
        }
      }
    } catch (error) {
      this.managementError.set(error instanceof HttpErrorResponse
        ? error.error?.error ?? (error.status === 404 ? 'Cet abonnement n’existe plus.' : 'Impossible d’enregistrer la modification.')
        : 'Impossible d’enregistrer la modification.');
    } finally {
      this.managing.set(false);
    }
  }

  protected canExtend(subscription: Subscription): boolean {
    return this.clientId() !== null
      && this.accountApi.current()?.role === 'Admin'
      && subscription.status === 'Active'
      && subscription.startDate !== null
      && subscription.endDate !== null
      && subscription.endDate > subscription.startDate
      && subscription.remainingSessions > 0;
  }

  protected openExtensionDialog(subscription: Subscription): void {
    if (!this.canExtend(subscription)) return;
    this.selectedExtension.set(subscription);
    this.newEndDate.set('');
    this.extensionReason.set('');
    this.extensionError.set('');
    this.extensionNotice.set('');
    this.extensionDialog?.nativeElement.showModal();
  }

  protected closeExtensionDialog(): void {
    const dialog = this.extensionDialog?.nativeElement;
    if (dialog?.open) dialog.close();
    this.selectedExtension.set(null);
    this.extensionError.set('');
  }

  protected closeExtensionDialogOnBackdrop(event: MouseEvent): void {
    if (event.target === this.extensionDialog?.nativeElement) this.closeExtensionDialog();
  }

  protected updateNewEndDate(event: Event): void {
    this.newEndDate.set((event.target as HTMLInputElement).value);
  }

  protected updateExtensionReason(event: Event): void {
    this.extensionReason.set((event.target as HTMLTextAreaElement).value);
  }

  protected formatFrenchDate(date: string): string {
    const [year, month, day] = date.split('-').map(Number);
    return new Intl.DateTimeFormat('fr-FR', {
      day: 'numeric',
      month: 'long',
      year: 'numeric',
      timeZone: 'UTC',
    }).format(Date.UTC(year, month - 1, day));
  }

  protected onExtensionDialogClosed(): void {
    this.selectedExtension.set(null);
    this.extensionError.set('');
  }

  protected confirmExtension(): void {
    const subscription = this.selectedExtension();
    const clientId = this.clientId();
    const newEndDate = this.newEndDate();
    const reason = this.extensionReason().trim();

    if (!subscription || clientId === null || !this.canExtend(subscription) || this.extensionSaving()) return;
    if (!newEndDate || newEndDate <= subscription.endDate!) {
      this.extensionError.set('La nouvelle date doit être postérieure à la date de fin actuelle.');
      return;
    }
    if (!reason || reason.length > 400) {
      this.extensionError.set('Le motif est obligatoire et ne peut pas dépasser 400 caractères.');
      return;
    }

    this.extensionSaving.set(true);
    this.extensionError.set('');
    this.subscriptionApi.extendForClient(clientId, subscription.id, { newEndDate, reason }).subscribe({
      next: (updated) => {
        this.subscriptions.update((items) =>
          items.map((item) => item.id === updated.id ? updated : item),
        );
        this.extensionNotice.set(newEndDate);
        this.extensionSaving.set(false);
        this.closeExtensionDialog();
      },
      error: (error: HttpErrorResponse) => {
        this.extensionSaving.set(false);
        this.extensionError.set(error.status === 400
          ? error.error?.errors?.newEndDate?.[0]
            ?? error.error?.errors?.reason?.[0]
            ?? 'La date ou le motif est invalide.'
          : error.status === 404
            ? 'Cet abonnement n’existe plus.'
            : error.status === 409
              ? 'Cet abonnement ne peut plus être prolongé.'
              : error.status === 401 || error.status === 403
                ? 'Seul un administrateur peut prolonger un abonnement.'
                : 'La prolongation a échoué. Réessayez dans un instant.');
      },
    });
  }
}
