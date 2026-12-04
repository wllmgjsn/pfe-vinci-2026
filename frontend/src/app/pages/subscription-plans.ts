import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { SubscriptionPlan, SubscriptionPlanApi } from '../core/subscription-plan-api.service';

@Component({
  imports: [RouterLink],
  templateUrl: './subscription-plans.html',
  styleUrl: './subscription-plans.css',
  host: { class: 'plans-page' },
})
export class SubscriptionPlans implements OnInit {
  private readonly subscriptionPlanApi = inject(SubscriptionPlanApi);
  private readonly priceFormatter = new Intl.NumberFormat('fr-FR', {
    style: 'currency',
    currency: 'EUR',
  });

  protected readonly plans = signal<SubscriptionPlan[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');

  async ngOnInit(): Promise<void> {
    await this.loadPlans();
  }

  protected formatPrice(price: number): string {
    return this.priceFormatter.format(price);
  }

  protected validityLabel(plan: SubscriptionPlan): string {
    if (plan.validityDuration === 0) {
      return 'Séance unique';
    }

    if (plan.durationUnit === 'Month') {
      return `${plan.validityDuration} mois`;
    }

    const unit = plan.validityDuration === 1 ? 'semaine' : 'semaines';
    return `${plan.validityDuration} ${unit}`;
  }

  protected retry(): void {
    void this.loadPlans();
  }

  private async loadPlans(): Promise<void> {
    this.loading.set(true);
    this.error.set('');

    try {
      this.plans.set(await firstValueFrom(this.subscriptionPlanApi.getAquabikePlans()));
    } catch (error) {
      this.error.set(
        error instanceof HttpErrorResponse && error.status === 0
          ? 'Impossible de joindre le serveur. Vérifie que le backend est démarré.'
          : 'Les formules n’ont pas pu être chargées. Réessaie plus tard.',
      );
    } finally {
      this.loading.set(false);
    }
  }
}