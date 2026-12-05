import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { Subscription, SubscriptionApi } from '../../core/subscription-api.service';
import { ActivityPlan, SubscriptionPlanApi } from '../../core/subscription-plan-api.service';
import { orderLines } from './order-dates';

/** Paiement cash : les formules disponibles, toutes activités confondues. */
@Component({
  imports: [CurrencyPipe, DatePipe, RouterLink],
  templateUrl: './cash-payment.html',
  styleUrl: './cash-payment.css',
})
export class CashPayment implements OnInit {
  private readonly planApi = inject(SubscriptionPlanApi);
  private readonly subscriptionApi = inject(SubscriptionApi);
  private readonly today = new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Brussels' }).format(new Date());

  protected readonly clientId = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));
  protected readonly plans = signal<ActivityPlan[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  /** Abonnements que le client a déjà. */
  private readonly current = signal<Subscription[]>([]);
  /** Dans l'ordre d'ajout, qui est aussi celui des abonnements ; une formule peut y revenir. */
  protected readonly selected = signal<ActivityPlan[]>([]);
  protected readonly lines = computed(() =>
    orderLines(this.selected(), this.current(), this.plans(), this.today),
  );
  protected readonly total = computed(() => this.selected().reduce((sum, plan) => sum + plan.price, 0));

  protected readonly activities = computed(() => {
    const groups = new Map<string, ActivityPlan[]>();
    for (const plan of this.plans()) {
      groups.set(plan.activityType, [...(groups.get(plan.activityType) ?? []), plan]);
    }
    return [...groups].map(([name, plans]) => ({ name, plans }));
  });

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
    this.selected.update((selected) => [...selected, plan]);
  }

  /** Retire le dernier ajout de cette formule. */
  protected remove(plan: ActivityPlan): void {
    this.selected.update((selected) => {
      const index = selected.lastIndexOf(plan);
      return selected.filter((_, position) => position !== index);
    });
  }

  protected validityLabel(plan: ActivityPlan): string {
    if (plan.validityDuration === 0) return 'Le jour de l’achat';
    if (plan.durationUnit === 'Month') return `${plan.validityDuration} mois`;
    return `${plan.validityDuration} ${plan.validityDuration === 1 ? 'semaine' : 'semaines'}`;
  }
}
