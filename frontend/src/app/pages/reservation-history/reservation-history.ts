import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import {
  ReservationHistoryApi,
  ReservationHistoryEntry,
  ReservationHistoryStatus,
} from '../../core/reservation-history-api.service';
import { PersonalSubscriptions } from '../personal-subscriptions/personal-subscriptions';

@Component({
  imports: [DatePipe, PersonalSubscriptions, RouterLink],
  templateUrl: './reservation-history.html',
  styleUrl: './reservation-history.css',
  host: { class: 'account-card' },
})
export class ReservationHistory implements OnInit {
  private readonly reservationHistoryApi = inject(ReservationHistoryApi);

  protected readonly upcomingReservations = signal<ReservationHistoryEntry[]>([]);
  protected readonly reservations = signal<ReservationHistoryEntry[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');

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

  protected statusLabel(status: ReservationHistoryStatus): string {
    switch (status) {
      case 'Confirmed':
        return 'Présence non renseignée';
      case 'Cancelled':
        return 'Annulée';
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
      case 'Present':
        return 'presente';
      case 'Absent':
        return 'absente';
    }
  }
}
