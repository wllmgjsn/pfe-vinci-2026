import { CurrencyPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ActivityPlan, SubscriptionPlanApi } from '../../core/subscription-plan-api.service';
import {
  PurchaseSummary,
  SubscriptionPurchaseApi,
} from '../../core/subscription-purchase-api.service';

type Step = 'summary' | 'payment';

/** Buy a subscription: summary, then simulated online payment. */
@Component({
  imports: [CurrencyPipe, RouterLink],
  templateUrl: './subscription-purchase.html',
  styleUrl: './subscription-purchase.css',
})
export class SubscriptionPurchase implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly planApi = inject(SubscriptionPlanApi);
  private readonly purchaseApi = inject(SubscriptionPurchaseApi);

  protected readonly plan = signal<ActivityPlan | null>(null);
  protected readonly summary = signal<PurchaseSummary | null>(null);
  protected readonly step = signal<Step>('summary');
  protected readonly loading = signal(true);
  protected readonly pending = signal(false);
  protected readonly error = signal('');

  protected activitiesLabel(plan: ActivityPlan): string {
    return plan.secondaryActivityType
      ? `${plan.activityType} + ${plan.secondaryActivityType}`
      : plan.activityType;
  }

  protected allocationLabel(plan: ActivityPlan): string | null {
    if (!plan.secondaryActivityType) return null;
    const secondaryCount = plan.secondarySessionCount ?? 0;
    return `${plan.sessionCount - secondaryCount} ${plan.activityType} + ${secondaryCount} ${plan.secondaryActivityType}`;
  }

  async ngOnInit(): Promise<void> {
    const planId = Number(this.route.snapshot.paramMap.get('planId'));

    try {
      const plans = await firstValueFrom(this.planApi.getAvailablePlans());
      // One-off sessions are bought from the schedule, not here.
      const plan = plans.find((item) => item.id === planId && item.validityDuration > 0) ?? null;
      this.plan.set(plan);

      if (plan) {
        await this.loadPreview();
      }
    } catch (error) {
      this.error.set(this.errorMessage(error));
    } finally {
      this.loading.set(false);
    }
  }

  protected async goToPayment(): Promise<void> {
    await this.run(async () => {
      this.summary.set(await firstValueFrom(this.purchaseApi.purchase(this.request())));
      this.step.set('payment');
    });
  }

  protected async pay(): Promise<void> {
    await this.run(async () => {
      await firstValueFrom(this.purchaseApi.simulatePayment(this.pendingId()));
      await this.router.navigateByUrl('/profil');
    });
  }

  protected async cancelPayment(): Promise<void> {
    await this.run(async () => {
      await firstValueFrom(this.purchaseApi.cancel(this.pendingId()));
      await this.router.navigateByUrl('/formules');
    });
  }

  private async loadPreview(): Promise<void> {
    this.summary.set(await firstValueFrom(this.purchaseApi.preview(this.request())));
  }

  private request() {
    return { planId: this.plan()!.id };
  }

  private pendingId(): number {
    return this.summary()!.subscriptionId!;
  }

  private async run(action: () => Promise<void>): Promise<void> {
    if (this.pending()) return;

    this.pending.set(true);
    this.error.set('');
    try {
      await action();
    } catch (error) {
      this.error.set(this.errorMessage(error));
    } finally {
      this.pending.set(false);
    }
  }

  private errorMessage(error: unknown): string {
    if (!(error instanceof HttpErrorResponse)) {
      return 'Une erreur est survenue. Réessayez dans un instant.';
    }

    switch (error.status) {
      case 0:
        return 'Impossible de joindre le serveur. Vérifiez que le backend est démarré.';
      case 404:
        return 'Cette formule n’est plus disponible.';
      case 409:
        return 'Cet achat a déjà été payé.';
      default:
        return 'L’achat n’a pas pu aboutir. Réessayez dans un instant.';
    }
  }
}