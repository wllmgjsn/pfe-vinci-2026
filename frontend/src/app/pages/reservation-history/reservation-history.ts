import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import {
  ReservationHistoryApi,
  ReservationHistoryEntry,
  ReservationHistoryStatus,
} from '../../core/reservation-history-api.service';

@Component({
  imports: [DatePipe],
  templateUrl: './reservation-history.html',
  styleUrl: './reservation-history.css',
  host: { class: 'account-card' },
})
export class ReservationHistory implements OnInit {
  private readonly reservationHistoryApi = inject(ReservationHistoryApi);

  protected readonly reservations = signal<ReservationHistoryEntry[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');

  protected readonly activityLabels = {
    Aquabike: 'Aquabike',
    Aquagym: 'Aquagym',
    Aquapower: 'Aquapower',
  };

  ngOnInit(): void {
    this.reservationHistoryApi.getMine().subscribe({
      next: (reservations) => {
        this.reservations.set(reservations);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.loading.set(false);
        this.error.set(error.status === 401
          ? 'Connectez-vous pour consulter votre historique.'
          : 'Impossible de charger votre historique. Réessayez dans un instant.');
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
