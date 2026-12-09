import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, ElementRef, inject, OnInit, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom, forkJoin } from 'rxjs';
import { Ui } from '../../core/ui.service';
import {
  CancellationJustification,
  ReservationHistoryApi,
  ReservationHistoryEntry,
  ReservationHistoryStatus,
} from '../../core/reservation-history-api.service';

@Component({
  imports: [DatePipe, FormsModule, RouterLink],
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

  private static readonly maxProofBytes = 5 * 1024 * 1024;
  private static readonly proofTypes = ['application/pdf', 'image/jpeg', 'image/png'];

  private readonly justificationDialog = viewChild.required<ElementRef<HTMLDialogElement>>('justificationDialog');
  private justificationAnswer?: (value: CancellationJustification | null) => void;
  protected readonly justificationQuestion = signal('');
  protected readonly justificationError = signal('');
  protected justificationComment = '';
  protected justificationFile: File | null = null;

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
      let justification: CancellationJustification | null = null;
      try {
        result = await firstValueFrom(this.reservationHistoryApi.cancel(reservation.sessionId));
      } catch (error) {
        if (!(error instanceof HttpErrorResponse) || !this.isConfirmationRequired(error)) {
          throw error;
        }

        justification = await this.askJustification(error.error.message);
        if (!justification) return;
        const hasContent = justification.comment !== '' || justification.file !== null;
        result = await firstValueFrom(
          this.reservationHistoryApi.cancel(reservation.sessionId, true, hasContent ? justification : null),
        );
        if (!hasContent) justification = null;
      }

      this.upcomingReservations.update((items) =>
        items.filter((item) => item.sessionId !== reservation.sessionId),
      );
      // L'annulation qui vient d'être faite est l'action la plus récente : elle passe en tête.
      this.reservations.update((items) => [
        {
          ...reservation,
          status: result.creditRestored ? ('Cancelled' as const) : ('LateCancelled' as const),
          hasJustification: justification !== null,
          hasProof: justification?.file != null,
          justificationAccepted: null,
        },
        ...items.filter((item) => item.sessionId !== reservation.sessionId),
      ]);
      this.ui.afficher(result.creditRestored
        ? 'Réservation annulée. Une séance a été rendue à votre abonnement.'
        : justification
          ? 'Réservation annulée. Votre justificatif sera examiné par le centre.'
          : 'Réservation annulée. La séance ne sera pas rendue à votre abonnement.');
    } catch (error) {
      this.ui.afficher(this.cancellationErrorMessage(error), true);
    } finally {
      this.cancellingSessionId.set(null);
    }
  }

  protected async deleteProof(reservation: ReservationHistoryEntry): Promise<void> {
    const confirmed = await this.ui.confirmer(
      'Supprimer le fichier joint à votre justificatif ? Votre commentaire est conservé.',
      true,
    );
    if (!confirmed) return;

    try {
      await firstValueFrom(this.reservationHistoryApi.deleteProof(reservation.sessionId));
      this.reservations.update((items) =>
        items.map((item) => (item.sessionId === reservation.sessionId ? { ...item, hasProof: false } : item)),
      );
      this.ui.afficher('Le fichier a été supprimé.');
    } catch {
      this.ui.afficher('Impossible de supprimer le fichier. Réessayez dans un instant.', true);
    }
  }

  protected justificationStatus(reservation: ReservationHistoryEntry): string | null {
    if (reservation.status !== 'LateCancelled' && !reservation.hasJustification) return null;
    if (!reservation.hasJustification) return null;
    if (reservation.justificationAccepted === true) return 'Justificatif accepté';
    if (reservation.justificationAccepted === false) return 'Justificatif refusé';
    return 'Justificatif en attente de validation';
  }

  private askJustification(message: string): Promise<CancellationJustification | null> {
    this.justificationAnswer?.(null);
    this.justificationQuestion.set(message);
    this.justificationError.set('');
    this.justificationComment = '';
    this.justificationFile = null;
    this.justificationDialog().nativeElement.showModal();
    return new Promise((resolve) => (this.justificationAnswer = resolve));
  }

  protected proofSelected(event: Event): void {
    const file = (event.target as HTMLInputElement).files?.[0] ?? null;
    this.justificationFile = null;
    this.justificationError.set('');
    if (!file) return;

    if (!ReservationHistory.proofTypes.includes(file.type)) {
      this.justificationError.set('Le fichier doit être un PDF, un JPEG ou un PNG.');
      (event.target as HTMLInputElement).value = '';
    } else if (file.size > ReservationHistory.maxProofBytes) {
      this.justificationError.set('Le fichier ne doit pas dépasser 5 Mo.');
      (event.target as HTMLInputElement).value = '';
    } else {
      this.justificationFile = file;
    }
  }

  protected submitJustification(): void {
    this.closeJustification({
      comment: this.justificationComment.trim(),
      file: this.justificationFile,
    });
  }

  protected dismissJustification(): void {
    this.closeJustification(null);
  }

  private closeJustification(value: CancellationJustification | null): void {
    const dialog = this.justificationDialog().nativeElement;
    if (dialog.open) dialog.close();
    const answer = this.justificationAnswer;
    this.justificationAnswer = undefined;
    answer?.(value);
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
