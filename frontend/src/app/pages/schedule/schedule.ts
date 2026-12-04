import { HttpErrorResponse } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { AccountApi } from '../../core/account-api.service';
import { Activity, BookingBlockReason, ScheduleApi, ScheduleSession } from '../../core/schedule-api.service';

/** Une journée de l'horaire et ses séances, triées par heure. */
interface ScheduleDay {
  date: Date;
  sessions: ScheduleSession[];
}

function startOfWeek(date: Date): Date {
  const monday = new Date(date.getFullYear(), date.getMonth(), date.getDate());
  monday.setDate(monday.getDate() - ((monday.getDay() + 6) % 7));
  return monday;
}

function addDays(date: Date, days: number): Date {
  const result = new Date(date);
  result.setDate(result.getDate() + days);
  return result;
}

function isSameDay(a: Date, b: Date): boolean {
  return (
    a.getFullYear() === b.getFullYear() &&
    a.getMonth() === b.getMonth() &&
    a.getDate() === b.getDate()
  );
}

/** UC03 : consulter l'horaire et les places restantes. */
@Component({
  imports: [DatePipe],
  templateUrl: './schedule.html',
  styles: [
    ':host { display: block; width: 100%; }',
    'h2::first-letter { text-transform: uppercase; }',
    '.carte.reservation-inactive { background: #eef0ef; border-color: #d7ddda; }',
    '.reservation-label { color: #43504b; font-weight: 600; }',
  ],
})
export class Schedule implements OnInit {
  private readonly scheduleApi = inject(ScheduleApi);
  private readonly accountApi = inject(AccountApi);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly isClient = computed(() => this.accountApi.current()?.role === 'Client');
  protected readonly bookingId = signal<number | null>(null);
  protected readonly bookingBlockLabels: Record<BookingBlockReason, string> = {
    DeadlinePassed: 'Délai de réservation dépassé',
    NoActiveSubscription: 'Aucun abonnement actif pour cette activité',
    OutsideValidity: 'Séance hors de la période de validité',
    NoCredits: 'Plus de séance sur ton abonnement',
  };
  protected readonly bookingFeedback = signal<{ sessionId: number; text: string; error: boolean } | null>(null);

  protected readonly sessions = signal<ScheduleSession[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly week = signal(0);
  protected readonly activities: Activity[] = ['Aquabike', 'Aquagym', 'Aquapower'];
  protected readonly activity = signal<Activity>('Aquabike');

  protected readonly weekStart = computed(() =>
    addDays(startOfWeek(new Date()), this.week() * 7),
  );

  protected readonly days = computed<ScheduleDay[]>(() =>
    Array.from({ length: 7 }, (_, i) => addDays(this.weekStart(), i))
      .map((date) => ({
        date,
        sessions: this.sessions()
        .filter((s) => s.activityType === this.activity() && isSameDay(new Date(s.startsAt), date))
        .sort((a, b) => a.startsAt.localeCompare(b.startsAt)),
      }))
      .filter((day) => day.sessions.length > 0),
  );

  async ngOnInit(): Promise<void> {
    if (!this.accountApi.current()) {
      // The public schedule remains available while the cookie session is checked.
      this.accountApi.session().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        error: () => undefined,
      });
    }

    try {
      this.sessions.set(await firstValueFrom(this.scheduleApi.getSchedule()));
    } catch {
      this.error.set("Impossible de charger l'horaire. Réessayez dans un instant.");
    } finally {
      this.loading.set(false);
    }
  }

  protected async book(sessionId: number): Promise<void> {
    if (this.bookingId() !== null) return;

    this.bookingId.set(sessionId);
    this.bookingFeedback.set(null);
    try {
      const booking = await firstValueFrom(this.scheduleApi.book(sessionId));
      this.sessions.update((sessions) => sessions.map((session) =>
        session.id === booking.sessionId
          ? { ...session, remainingPlaces: booking.remainingPlaces, isBooked: true }
          : session,
      ));
      const credits = booking.remainingCredits;
      this.bookingFeedback.set({
        sessionId,
        text: `Réservation confirmée. Il te reste ${credits} séance${credits > 1 ? 's' : ''} sur ton abonnement.`,
        error: false,
      });
      await this.refreshAfterBooking();
    } catch (error) {
      this.bookingFeedback.set({
        sessionId,
        text: error instanceof HttpErrorResponse && error.status === 401
          ? 'Reconnecte-toi pour réserver une séance.'
          : error instanceof HttpErrorResponse && typeof error.error?.error === 'string'
            ? error.error.error
            : 'Impossible de réserver la séance. Réessaie dans un instant.',
        error: true,
      });
    } finally {
      this.bookingId.set(null);
    }
  }

  private async refreshAfterBooking(): Promise<void> {
    try {
      this.sessions.set(await firstValueFrom(this.scheduleApi.getSchedule()));
    } catch {
      this.bookingFeedback.update((feedback) => feedback && ({
        ...feedback,
        text: `${feedback.text} Recharge l’horaire pour actualiser les autres séances.`,
      }));
    }
  }

  protected changeWeek(delta: number): void {
    this.week.update((w) => w + delta);
  }
}
