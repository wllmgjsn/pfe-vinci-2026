import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import { Activity } from './schedule-api.service';

export type ReservationHistoryStatus = 'Confirmed' | 'Cancelled' | 'LateCancelled' | 'Present' | 'Absent';

export interface ReservationHistoryEntry {
  sessionId: number;
  startsAt: string;
  activityType: Activity;
  status: ReservationHistoryStatus;
  planName: string;
  /** null = en attente (ou aucun justificatif) ; sinon décision du centre. */
  justificationAccepted?: boolean | null;
  hasJustification?: boolean;
  hasProof?: boolean;
}

export interface CancellationJustification {
  comment: string;
  file: File | null;
}

@Injectable({ providedIn: 'root' })
export class ReservationHistoryApi {
  private readonly http = inject(HttpClient);

  getMine(): Observable<ReservationHistoryEntry[]> {
    return this.http.get<ReservationHistoryEntry[]>('/api/reservations/me/history');
  }

  getUpcoming(): Observable<ReservationHistoryEntry[]> {
    return this.http.get<ReservationHistoryEntry[]>('/api/reservations/me/upcoming');
  }

  cancel(
    sessionId: number,
    confirmAfterDeadline = false,
    justification: CancellationJustification | null = null,
  ): Observable<{ creditRestored: boolean }> {
    const url = `/api/reservations/me/${sessionId}/cancel`;
    if (!justification) {
      return this.http.post<{ creditRestored: boolean }>(url, { confirmAfterDeadline });
    }

    const body = new FormData();
    body.append('confirmAfterDeadline', String(confirmAfterDeadline));
    body.append('comment', justification.comment);
    if (justification.file) {
      body.append('proof', justification.file);
    }
    return this.http.post<{ creditRestored: boolean }>(url, body);
  }

  deleteProof(sessionId: number): Observable<void> {
    return this.http.delete<void>(`/api/reservations/me/${sessionId}/justificatif/proof`);
  }
}
