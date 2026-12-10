import { CurrencyPipe, DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ScheduleApi, SingleSessionSummary } from '../../core/schedule-api.service';

@Component({
  imports: [CurrencyPipe, DatePipe, RouterLink],
  templateUrl: './single-session-payment.html',
  styleUrl: '../subscription-purchase/subscription-purchase.css',
})
export class SingleSessionPayment implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(ScheduleApi);
  protected readonly sessionId = Number(this.route.snapshot.paramMap.get('sessionId'));

  protected readonly summary = signal<SingleSessionSummary | null>(null);
  protected readonly loading = signal(true);
  protected readonly pending = signal(false);
  protected readonly booked = signal(false);
  protected readonly error = signal('');

  async ngOnInit(): Promise<void> {
    try {
      this.summary.set(await firstValueFrom(this.api.previewSingleSession(this.sessionId)));
    } catch (error) {
      this.error.set(this.errorMessage(error));
    } finally {
      this.loading.set(false);
    }
  }

  protected async pay(): Promise<void> {
    if (!this.summary() || this.pending() || this.booked()) return;

    this.pending.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.simulateSingleSessionPayment(this.sessionId));
      this.booked.set(true);
    } catch (error) {
      this.error.set(this.errorMessage(error));
    } finally {
      this.pending.set(false);
    }
  }

  private errorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      if (typeof error.error?.error === 'string') return error.error.error;
      if (error.status === 401) return 'Reconnectez-vous pour réserver cette séance.';
    }

    return 'Impossible de réserver cette séance. Réessayez dans un instant.';
  }
}
