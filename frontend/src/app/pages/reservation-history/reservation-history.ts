import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom, forkJoin } from 'rxjs';
import { Ui } from '../../core/ui.service';
import {
  ReservationHistoryApi,
  ReservationHistoryEntry,
  ReservationHistoryStatus,
} from '../../core/reservation-history-api.service';

@Component({
  imports: [DatePipe, RouterLink],
  templateUrl: './reservation-history.html',
  styleUrl: './reservation-history.css',
  host: { class: 'account-card' },
})
export class ReservationHistory implements OnInit {
  private readonly reservationHistoryApi = inject(ReservationHistoryApi);
  private readonly ui = inject(Ui);

  protected readonly upcomingReservations = signal<ReservationHistoryEntry[]>([]);
  protected readonly reservations = signal<ReservationHistoryEntry[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly cancellingSessionId = signal<number | null>(null);
  protected readonly historyOpen = signal(false);

  protected readonly activityLabels = {
    Aquabike: 'Aquabike',
    Aquagym: 'Aquagym',
    Aquapower: 'Aquapower',
  };

  ngOnInit(): void {
    forkJoin({
      upcoming: this.reservationHistoryApi.getUpcoming(),
      history: this.reservationHistoryApi.getMine(),
    }).subscribe({
      next: ({ upcoming, history }) => {
        this.upcomingReservations.set(upcoming);
        this.reservations.set(history);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.loading.set(false);
        this.error.set(error.status === 401
          ? 'Connectez-vous pour consulter vos réservations.'
          : 'Impossible de charger vos réservations. Réessayez dans un instant.');
      },
    });
  }

  protected async cancelReservation(reservation: ReservationHistoryEntry): Promise<void> {
    if (this.cancellingSessionId() !== null) return;

    this.cancellingSessionId.set(reservation.sessionId);
    try {
      let result: { creditRestored: boolean };
      try {
        result = await firstValueFrom(this.reservationHistoryApi.cancel(reservation.sessionId));
      } catch (error) {
        if (!(error instanceof HttpErrorResponse) || !this.isConfirmationRequired(error)) {
          throw error;
        }

        const confirmed = await this.ui.confirmer(error.error.message, true);
        if (!confirmed) return;
        result = await firstValueFrom(
          this.reservationHistoryApi.cancel(reservation.sessionId, true),
        );
      }

      this.upcomingReservations.update((items) =>
        items.filter((item) => item.sessionId !== reservation.sessionId),
      );
      // L'annulation qui vient d'être faite est l'action la plus récente : elle passe en tête.
      this.reservations.update((items) => [
        { ...reservation, status: 'Cancelled' as const },
        ...items.filter((item) => item.sessionId !== reservation.sessionId),
      ]);
      this.ui.afficher(result.creditRestored
        ? 'Réservation annulée. Une séance a été rendue à votre abonnement.'
        : 'Réservation annulée. La séance ne sera pas rendue à votre abonnement.');
    } catch (error) {
      this.ui.afficher(this.cancellationErrorMessage(error), true);
    } finally {
      this.cancellingSessionId.set(null);
    }
  }

  private isConfirmationRequired(error: HttpErrorResponse): boolean {
    return error.status === 409
      && typeof error.error === 'object'
      && error.error !== null
      && error.error.code === 'confirmation_required'
      && typeof error.error.message === 'string';
  }

  private cancellationErrorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      if (typeof error.error === 'object' && error.error !== null && typeof error.error.error === 'string') {
        return error.error.error;
      }
      if (error.status === 401) return 'Connectez-vous pour annuler une réservation.';
    }
    return 'Impossible d’annuler cette réservation. Réessayez dans un instant.';
  }

  protected statusLabel(status: ReservationHistoryStatus): string {
    switch (status) {
      case 'Confirmed':
        return 'Présence non renseignée';
      case 'Cancelled':
        return 'Annulée';
      case 'LateCancelled':
        return 'Annulée tardivement';
      case 'Present':
        return 'Présente';
      case 'Absent':
        return 'Absente';
    }
  }

  protected statusClass(status: ReservationHistoryStatus): string {
    switch (status) {
      case 'Confirmed':
        return 'presence-inconnue';
      case 'Cancelled':
        return 'annulee';
      case 'LateCancelled':
        return 'annulee';
      case 'Present':
        return 'presente';
      case 'Absent':
        return 'absente';
    }
  }
}
