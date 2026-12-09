import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

export type SessionStatus = 'Scheduled' | 'Cancelled';
export type BookingBlockReason = 'DeadlinePassed' | 'NoActiveSubscription' | 'OutsideValidity' | 'NoCredits';
export type Activity = 'Aquabike' | 'Aquagym' | 'Aquapower';
export type AttendanceStatus = 'Present' | 'Absent';

/** Session returned by GET /api/sessions (ScheduleSessionResponse in the backend). */
export interface ScheduleSession {
  id: number;
  activityType: Activity;
  startsAt: string;
  maxParticipants: number;
  remainingPlaces: number;
  status: SessionStatus;
  cancellationReason: string | null;
  isBooked: boolean;
  bookingBlockReason: BookingBlockReason | null;
  singleSessionPrice: number | null;
  /** Booking sets or moves a subscription's validity period and requires client confirmation. */
  needsSubscriptionChoice?: boolean;
  bookingWarning?: string | null;
  /** The first cancelled one-off session credit that can be reused for this booking. */
  reusableSingleSessionId?: number | null;
  reusableSingleSessionCount?: number;
}

/** Participant returned by GET /api/sessions/{id}/participants. */
export interface SessionParticipant {
  clientId: number;
  firstName: string;
  lastName: string;
  status: string;
  subscriptionPlanName: string;
  subscriptionStatus: string;
}

export interface ClientSearchResult {
  id: number;
  firstName: string;
  lastName: string;
}

export interface AddClientToSessionRequest {
  clientId: number;
  confirmOverride: boolean;
}

export interface CancelSessionRequest {
  reason: string;
}

export interface SingleSessionSummary {
  activityType: Activity;
  startsAt: string;
  price: number;
}

export interface BookingResponse {
  sessionId: number;
  remainingPlaces: number;
  remainingCredits: number;
  planName: string;
}

/** Subscription that can cover the session. startDate and endDate describe the period after booking. */
export interface BookingOption {
  subscriptionId: number;
  planName: string;
  remainingSessions: number;
  startDate: string;
  endDate: string;
  /** A null value means no sessions have been booked with this subscription. */
  currentStartDate: string | null;
}

export interface BookingOptions {
  options: BookingOption[];
  unavailable: { subscriptionId: number; planName: string; reason: string }[];
}

@Injectable({ providedIn: 'root' })
export class ScheduleApi {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api/sessions';

  getSchedule(): Observable<ScheduleSession[]> {
    return this.http.get<ScheduleSession[]>(this.baseUrl);
  }

  getParticipants(sessionId: number): Observable<SessionParticipant[]> {
    return this.http.get<SessionParticipant[]>(`${this.baseUrl}/${sessionId}/participants`);
  }

  updateAttendance(
    sessionId: number,
    clientId: number,
    status: AttendanceStatus,
  ): Observable<void> {
    return this.http.put<void>(
      `${this.baseUrl}/${sessionId}/participants/${clientId}/attendance`,
      { status },
    );
  }

  searchClients(query: string): Observable<ClientSearchResult[]> {
    return this.http.get<ClientSearchResult[]>('/api/clients', { params: { query } });
  }

  addClientToSession(
    sessionId: number,
    request: AddClientToSessionRequest,
  ): Observable<SessionParticipant> {
    return this.http.post<SessionParticipant>(`${this.baseUrl}/${sessionId}/participants`, request);
  }

  removeClientFromSession(sessionId: number, clientId: number): Observable<void> {
    return this.http.delete<void>(`${this.baseUrl}/${sessionId}/participants/${clientId}`);
  }

  cancelSession(sessionId: number, request: CancelSessionRequest): Observable<void> {
    return this.http.post<void>(`${this.baseUrl}/${sessionId}/cancel`, request);
  }

  book(sessionId: number, subscriptionId?: number): Observable<BookingResponse> {
    return this.http.post<BookingResponse>(
      `${this.baseUrl}/${sessionId}/reservations`,
      subscriptionId === undefined ? {} : { subscriptionId },
    );
  }

  getBookingOptions(sessionId: number): Observable<BookingOptions> {
    return this.http.get<BookingOptions>(`${this.baseUrl}/${sessionId}/reservations/options`);
  }

  previewSingleSession(sessionId: number): Observable<SingleSessionSummary> {
    return this.http.get<SingleSessionSummary>(`${this.baseUrl}/${sessionId}/reservations/single`);
  }

  simulateSingleSessionPayment(sessionId: number): Observable<BookingResponse> {
    return this.http.post<BookingResponse>(
      `${this.baseUrl}/${sessionId}/reservations/single/simulate-payment`,
      {},
    );
  }
}
