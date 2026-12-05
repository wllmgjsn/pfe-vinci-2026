import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Subscription, SubscriptionApi } from '../../core/subscription-api.service';
import { ActivityPlan, SubscriptionPlanApi } from '../../core/subscription-plan-api.service';
import { orderLines } from './order-dates';

/** Paiement au comptoir (cash ou carte) : les formules disponibles, toutes activités confondues. */
@Component({
  imports: [CurrencyPipe, DatePipe, RouterLink],
  templateUrl: './cash-payment.html',
  styleUrl: './cash-payment.css',
})
export class CashPayment implements OnInit {
  private readonly planApi = inject(SubscriptionPlanApi);
  private readonly subscriptionApi = inject(SubscriptionApi);
  protected readonly today = new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Europe/Brussels',
  }).format(new Date());

  protected readonly clientId = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));
  protected readonly plans = signal<ActivityPlan[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  /** Abonnements que le client a déjà. */
  private readonly current = signal<Subscription[]>([]);
  /** Dans l'ordre d'ajout, qui est aussi celui des abonnements ; une formule peut y revenir. */
  protected readonly selected = signal<ActivityPlan[]>([]);
  /** Jour choisi pour les séances uniques, par position dans `selected`. */
  private readonly oneOffDates = signal<(string | undefined)[]>([]);
  protected readonly lines = computed(() =>
    orderLines(this.selected(), this.current(), this.plans(), this.today, this.oneOffDates()),
  );
  /** Une date effacée ou passée bloque la validation. */
  protected readonly datesValid = computed(() =>
    this.lines().every((line) => line.plan.validityDuration !== 0 || line.startDate >= this.today),
  );
  protected readonly total = computed(() =>
    this.selected().reduce((sum, plan) => sum + plan.price, 0),
  );

  protected readonly activities = computed(() => {
    const groups = new Map<string, ActivityPlan[]>();
    for (const plan of this.plans()) {
      groups.set(plan.activityType, [...(groups.get(plan.activityType) ?? []), plan]);
    }
    return [...groups].map(([name, plans]) => ({ name, plans }));
  });

  /** Carte sur le terminal ; sinon cash. */
  protected readonly byCard = signal(false);

  /** Mot à recopier pour débloquer l'enregistrement. */
  protected readonly confirmation = signal('');
  protected readonly confirmed = computed(() => this.confirmation().trim() === 'VALIDER');
  protected readonly saving = signal(false);
  protected readonly saved = signal(false);
  protected readonly saveError = signal('');

  ngOnInit(): void {
    forkJoin({
      plans: this.planApi.getAllPlans(),
      current: this.subscriptionApi.getForClient(this.clientId),
    }).subscribe({
      next: ({ plans, current }) => {
        this.plans.set(plans);
        this.current.set(current);
        this.loading.set(false);
      },
      error: () => {
        this.error.set('Impossible de charger les formules. Réessaie dans un instant.');
        this.loading.set(false);
      },
    });
  }

  protected quantity(plan: ActivityPlan): number {
    return this.selected().filter((item) => item === plan).length;
  }

  protected add(plan: ActivityPlan): void {
    this.resetConfirmation();
    this.selected.update((selected) => [...selected, plan]);
  }

  protected setByCard(byCard: boolean): void {
    this.resetConfirmation();
    this.byCard.set(byCard);
  }

  /** Retire le dernier ajout de cette formule. */
  protected remove(plan: ActivityPlan): void {
    const index = this.selected().lastIndexOf(plan);
    if (index < 0) return;
    this.resetConfirmation();
    const others = <T>(items: T[]) => items.filter((_, position) => position !== index);
    // Les dates suivent leur ligne.
    this.oneOffDates.update((dates) => others(Array.from(this.selected(), (_, i) => dates[i])));
    this.selected.update(others);
  }

  protected setOneOffDate(index: number, date: string): void {
    this.resetConfirmation();
    this.oneOffDates.update((dates) => {
      const next = [...dates];
      next[index] = date;
      return next;
    });
  }

  protected submit(): void {
    if (!this.confirmed() || !this.datesValid() || this.saving() || !this.selected().length) return;
    this.saving.set(true);
    this.saveError.set('');
    const planIds = this.selected().map((plan) => plan.id);
    const paymentMethod = this.byCard() ? 'Card' : 'Cash';
    const oneOffDates = this.lines()
      .filter((line) => line.plan.validityDuration === 0)
      .map((line) => line.startDate);
    this.subscriptionApi
      .sellAtCounter(this.clientId, planIds, paymentMethod, oneOffDates)
      .subscribe({
        next: () => {
          this.selected.set([]);
          this.oneOffDates.set([]);
          this.confirmation.set('');
          // La vente suivante repart du mode par défaut.
          this.byCard.set(false);
          this.saving.set(false);
          this.saved.set(true);
          // Les dates de la commande suivante tiennent compte de ces abonnements.
          this.subscriptionApi.getForClient(this.clientId).subscribe({
            next: (current) => this.current.set(current),
            error: () =>
              this.error.set('Paiement enregistré. Recharge la page avant une autre vente.'),
          });
        },
        error: () => {
          this.saving.set(false);
          this.saveError.set(
            'L’enregistrement n’a pas pu être confirmé. Vérifie les abonnements du client avant de réessayer.',
          );
        },
      });
  }

  /** La confirmation vaut pour la commande affichée : la modifier l'annule. */
  private resetConfirmation(): void {
    this.confirmation.set('');
    this.saved.set(false);
    this.saveError.set('');
  }

  protected validityLabel(plan: ActivityPlan): string {
    if (plan.validityDuration === 0) return 'Le jour de la séance';
    if (plan.durationUnit === 'Month') return `${plan.validityDuration} mois`;
    return `${plan.validityDuration} ${plan.validityDuration === 1 ? 'semaine' : 'semaines'}`;
  }
}
