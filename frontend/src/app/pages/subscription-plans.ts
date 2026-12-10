import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink, RouterLinkActive } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AccountApi } from '../core/account-api.service';
import { STAFF_ROLES } from '../core/staff.guard';
import { Activity } from '../core/schedule-api.service';
import { ActivityPlan, SubscriptionPlanApi } from '../core/subscription-plan-api.service';
import { SUBSCRIPTION_CATEGORIES } from './subscription-activities';

type PlanCategory = Activity | 'Mixed';

@Component({
  imports: [RouterLink, RouterLinkActive],
  templateUrl: './subscription-plans.html',
  styleUrl: './subscription-plans.css',
  host: { class: 'plans-page' },
})
export class SubscriptionPlans implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly subscriptionPlanApi = inject(SubscriptionPlanApi);
  private readonly accountApi = inject(AccountApi);
  private requestId = 0;
  private readonly priceFormatter = new Intl.NumberFormat('fr-FR', {
    style: 'currency',
    currency: 'EUR',
  });

  protected readonly categories = SUBSCRIPTION_CATEGORIES;
  protected readonly activityType = signal<PlanCategory | null>(null);
  protected readonly plans = signal<ActivityPlan[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  // Staff members do not buy subscriptions.
  protected readonly isStaff = computed(() => STAFF_ROLES.includes(this.accountApi.current()?.role ?? ''));

  ngOnInit(): void {
    this.route.paramMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const activity = this.toActivity(params.get('activity'));
      if (!activity) {
        void this.router.navigateByUrl('/formules');
        return;
      }

      this.activityType.set(activity);
      void this.loadPlans(activity);
    });
  }

  protected formatPrice(price: number): string {
    return this.priceFormatter.format(price);
  }

  protected pricePerSession(plan: ActivityPlan): string | null {
    if (plan.sessionCount <= 1 || !Number.isFinite(plan.price) || !Number.isFinite(plan.sessionCount)) {
      return null;
    }

    return this.formatPrice(plan.price / plan.sessionCount);
  }

  protected secondaryShare(plan: ActivityPlan): number {
    return plan.sessionCount > 0 ? ((plan.secondarySessionCount ?? 0) / plan.sessionCount) * 100 : 0;
  }

  protected choiceLabel(plan: ActivityPlan): string {
    if (!this.accountApi.current()) {
      return 'Se connecter pour choisir';
    }

    return plan.validityDuration === 0 ? 'Voir les créneaux' : 'Choisir ce pack';
  }

  protected categoryLabel(): string {
    return this.activityType() === 'Mixed' ? 'Packs mixtes' : this.activityType() ?? '';
  }

  protected allocationLabel(plan: ActivityPlan): string | null {
    if (!plan.secondaryActivityType) return null;
    const secondaryCount = plan.secondarySessionCount ?? 0;
    return `${plan.sessionCount - secondaryCount} ${plan.activityType} + ${secondaryCount} ${plan.secondaryActivityType}`;
  }

  protected validityLabel(plan: ActivityPlan): string {
    if (plan.validityDuration === 0) {
      return 'Séance unique';
    }

    if (plan.durationUnit === 'Month') {
      return `${plan.validityDuration} mois`;
    }

    const unit = plan.validityDuration === 1 ? 'semaine' : 'semaines';
    return `${plan.validityDuration} ${unit}`;
  }

  // Visitors log in first. One-off sessions are bought from the schedule.
  protected choiceLink(plan: ActivityPlan): string | (string | number)[] {
    if (!this.accountApi.current()) {
      return '/connexion';
    }

    return plan.validityDuration === 0 ? '/horaires' : ['/formules', plan.id, 'achat'];
  }

  /** A one-off plan opens the schedule on its own activity. */
  protected choiceQuery(plan: ActivityPlan): Record<string, string> | null {
    const activity = this.activityType();
    return this.accountApi.current() && plan.validityDuration === 0 && activity ? { activite: activity } : null;
  }

  protected retry(): void {
    const activity = this.activityType();
    if (activity) {
      void this.loadPlans(activity);
    }
  }

  private async loadPlans(category: PlanCategory): Promise<void> {
    const requestId = ++this.requestId;
    this.loading.set(true);
    this.error.set('');

    try {
      const plans = await firstValueFrom(this.subscriptionPlanApi.getAvailablePlans());
      if (requestId === this.requestId) {
        this.plans.set(plans.filter((plan) => category === 'Mixed'
          ? Boolean(plan.secondaryActivityType)
          : plan.activityType === category && !plan.secondaryActivityType));
      }
    } catch (error) {
      if (requestId === this.requestId) {
        this.error.set(
          error instanceof HttpErrorResponse && error.status === 0
            ? 'Impossible de joindre le serveur. Vérifiez que le backend est démarré.'
            : 'Les formules n’ont pas pu être chargées. Réessayez plus tard.',
        );
      }
    } finally {
      if (requestId === this.requestId) {
        this.loading.set(false);
      }
    }
  }

  private toActivity(value: string | null): PlanCategory | null {
    if (value === 'aquabike') return 'Aquabike';
    if (value === 'aquapower') return 'Aquapower';
    if (value === 'aquagym') return 'Aquagym';
    if (value === 'mixtes') return 'Mixed';
    return null;
  }
}