import { CurrencyPipe, DatePipe, NgTemplateOutlet } from '@angular/common';
import {
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { catchError, finalize, firstValueFrom, of, Subject, switchMap, tap, timer } from 'rxjs';
import { AccountApi } from '../../core/account-api.service';
import { STAFF_ROLES } from '../../core/staff.guard';
import {
  Activity,
  BookingBlockReason,
  BookingOptions,
  BookingResponse,
  ClientSearchResult,
  AttendanceStatus,
  ScheduleApi,
  ScheduleSession,
  SessionParticipant,
} from '../../core/schedule-api.service';

type CalendarView = 'month' | 'week';

/** A day in either calendar view. */
interface CalendarDay {
  key: number;
  date: Date;
  sessions: readonly ScheduleSession[];
  /** No sessions were returned for this day. */
  empty: boolean;
  /** All sessions that day are full and none is cancelled. */
  full: boolean;
  /** No session can be booked that day and at least one is cancelled. */
  unavailable: boolean;
}

const SUBSCRIPTION_STATUS_LABELS: Readonly<Record<string, string>> = {
  PendingPayment: 'En attente de paiement',
  Inactive: 'Non actif',
  Active: 'Actif',
  Expired: 'Expiré',
  Refunded: 'Remboursé',
  Removed: 'Supprimé',
};

const ATTENDANCE_STATUS_LABELS: Readonly<Record<string, string>> = {
  Confirmed: 'Non renseignée',
  Present: 'Présent',
  Absent: 'Absent',
};

function startOfWeek(date: Date): Date {
  return addDays(date, -((date.getUTCDay() + 6) % 7));
}

function addDays(date: Date, days: number): Date {
  const result = new Date(date);
  result.setUTCDate(result.getUTCDate() + days);
  return result;
}

function startOfMonth(date: Date): Date {
  return new Date(Date.UTC(date.getUTCFullYear(), date.getUTCMonth(), 1));
}

const SESSION_DATE_FORMATTER = new Intl.DateTimeFormat('fr-CA', {
  timeZone: 'Europe/Brussels',
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
});

const SESSION_TIME_FORMATTER = new Intl.DateTimeFormat('fr-BE', {
  timeZone: 'Europe/Brussels',
  hour: '2-digit',
  minute: '2-digit',
  hourCycle: 'h23',
});

/** UTC midnight stores the Brussels calendar date independently of the browser's zone. */
function brusselsDay(value: Date): Date {
  const parts = SESSION_DATE_FORMATTER.formatToParts(value);
  const year = Number(parts.find((part) => part.type === 'year')?.value);
  const month = Number(parts.find((part) => part.type === 'month')?.value);
  const day = Number(parts.find((part) => part.type === 'day')?.value);
  return new Date(Date.UTC(year, month - 1, day));
}

/** UC03: browse the schedule and view available places. */
@Component({
  imports: [CurrencyPipe, DatePipe, NgTemplateOutlet, RouterLink],
  templateUrl: './schedule.html',
  styleUrls: ['./schedule.css', './schedule-calendar.css', './schedule-add-client.css'],
  host: { class: 'schedule-page' },
})
export class Schedule implements OnInit {
  private readonly scheduleApi = inject(ScheduleApi);
  private readonly accountApi = inject(AccountApi);
  private readonly route = inject(ActivatedRoute);
  private readonly participantsDialog =
    viewChild<ElementRef<HTMLDialogElement>>('participantsDialog');
  private readonly cancellationDialog =
    viewChild<ElementRef<HTMLDialogElement>>('cancellationDialog');
  private requestSequence = 0;
  private cancellationParticipantRequestSequence = 0;

  private readonly openParticipantsDialog = effect(() => {
    const dialog = this.participantsDialog()?.nativeElement;
    if (dialog && !dialog.open) dialog.showModal();
  });
  private readonly choiceDialog = viewChild<ElementRef<HTMLDialogElement>>('choiceDialog');
  private readonly openChoiceDialog = effect(() => {
    const dialog = this.choiceDialog()?.nativeElement;
    if (dialog && !dialog.open) dialog.showModal();
  });
  private readonly openCancellationDialog = effect(() => {
    const dialog = this.cancellationDialog()?.nativeElement;
    if (dialog && !dialog.open) dialog.showModal();
  });

  private readonly destroyRef = inject(DestroyRef);

  protected readonly isClient = computed(() => this.accountApi.current()?.role === 'Client');
  protected readonly bookingId = signal<number | null>(null);
  protected readonly bookingBlockLabels: Record<BookingBlockReason, string> = {
    DeadlinePassed: 'Délai de réservation dépassé',
    NoActiveSubscription: 'Aucun abonnement pour cette activité',
    OutsideValidity: 'Séance hors de la période de validité',
    NoCredits: 'Plus de séance sur votre abonnement',
  };
  protected readonly bookingFeedback = signal<{ sessionId: number; text: string; error: boolean } | null>(null);
  /** Subscription choice dialog shown when booking sets the validity period. */
  protected readonly subscriptionChoice =
    signal<(BookingOptions & { session: ScheduleSession }) | null>(null);
  protected readonly chosenSubscriptionId = signal<number | null>(null);

  protected readonly sessions = signal<ScheduleSession[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  protected readonly activities: Activity[] = ['Aquabike', 'Aquagym', 'Aquapower'];
  protected readonly activity = signal<Activity>('Aquabike');
  protected readonly canViewParticipants = computed(() =>
    STAFF_ROLES.includes(this.accountApi.current()?.role ?? ''),
  );
  protected readonly canAddClientToSession = computed(() =>
    STAFF_ROLES.includes(this.accountApi.current()?.role ?? ''),
  );
  protected readonly canRemoveClientFromSession = computed(
    () => this.accountApi.current()?.role === 'Admin',
  );
  protected readonly selectedSession = signal<ScheduleSession | null>(null);
  protected readonly cancellationSession = signal<ScheduleSession | null>(null);
  protected readonly participants = signal<SessionParticipant[]>([]);
  protected readonly participantsLoading = signal(false);
  protected readonly participantsError = signal('');
  protected readonly addClientMode = signal(false);
  protected readonly clientSearchQuery = signal('');
  protected readonly clientSearchResults = signal<ClientSearchResult[]>([]);
  protected readonly selectedClient = signal<ClientSearchResult | null>(null);
  protected readonly clientSearchLoading = signal(false);
  protected readonly clientSearchCompleted = signal(false);
  protected readonly clientSearchError = signal('');
  protected readonly clientAdditionLoading = signal(false);
  protected readonly clientAdditionError = signal('');
  protected readonly clientAdditionWarnings = signal<string[]>([]);
  protected readonly confirmationPending = signal(false);
  protected readonly additionNotice = signal('');
  protected readonly participantPendingRemoval = signal<SessionParticipant | null>(null);
  protected readonly participantRemovalLoading = signal(false);
  protected readonly participantRemovalError = signal('');
  protected readonly participantRemovalNotice = signal('');
  protected readonly cancellationParticipants = signal<SessionParticipant[]>([]);
  protected readonly cancellationParticipantsLoading = signal(false);
  protected readonly cancellationParticipantsError = signal('');
  protected readonly cancellationCompleted = signal(false);
  protected readonly cancellationReason = signal('');
  protected readonly cancellationLoading = signal(false);
  protected readonly cancellationError = signal('');
  protected readonly cancellationNotice = signal('');
  protected readonly cancellationNoticeIsError = signal(false);
  private cancellationRequestSequence = 0;
  private readonly clientSearchTerms = new Subject<string>();

  constructor() {
    this.clientSearchTerms
      .pipe(
        switchMap((term) => {
          const query = term.trim();
          this.clientSearchCompleted.set(false);
          this.clientSearchError.set('');

          if (!query) {
            this.clientSearchLoading.set(false);
            return of<ClientSearchResult[] | null>([]);
          }

          this.clientSearchLoading.set(true);
          return timer(300).pipe(
            switchMap(() => this.scheduleApi.searchClients(query)),
            tap(() => this.clientSearchCompleted.set(true)),
            catchError((error: unknown) => {
              this.clientSearchError.set(this.clientSearchErrorMessage(error));
              return of<ClientSearchResult[] | null>(null);
            }),
            finalize(() => this.clientSearchLoading.set(false)),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((clients) => {
        if (clients !== null) this.clientSearchResults.set(clients);
      });
  }
  protected readonly attendanceUpdating = signal(false);
  protected readonly attendanceError = signal('');

  protected readonly weekdays = ['Lun', 'Mar', 'Mer', 'Jeu', 'Ven', 'Sam', 'Dim'];
  protected readonly calendarView = signal<CalendarView>('month');
  protected readonly today = brusselsDay(new Date(Date.now())).getTime();
  private readonly pickedMonth = signal<Date | null>(null);
  private readonly pickedDay = signal<number | null>(null);
  private readonly pickedSessionId = signal<number | null>(null);

  /** Sessions for the activity grouped by day starting with the current week, sorted by time. */
  private readonly sessionsByDay = computed(() => {
    const from = startOfWeek(new Date(this.today)).getTime();
    const byDay = new Map<number, ScheduleSession[]>();
    const sorted = this.sessions()
      .filter((s) => s.activityType === this.activity())
      .sort((a, b) => Date.parse(a.startsAt) - Date.parse(b.startsAt));
    for (const session of sorted) {
      const key = brusselsDay(new Date(session.startsAt)).getTime();
      if (key < from) continue;
      byDay.set(key, [...(byDay.get(key) ?? []), session]);
    }
    return byDay;
  });

  private readonly sessionDays = computed(() => [...this.sessionsByDay().keys()].sort((a, b) => a - b));

  /** Displays the selected month or falls back to the month of the next session. */
  protected readonly month = computed(() => {
    const today = this.today;
    const days = this.sessionDays();
    const next = days.find((key) => key >= today) ?? days.at(-1) ?? today;
    return this.pickedMonth() ?? startOfMonth(new Date(next));
  });


  /** Uses the selected day or the first upcoming day of the displayed month. */
  protected readonly selectedDay = computed<number | null>(() => {
    const month = this.month().getTime();
    const inMonth = this.sessionDays().filter(
      (key) => startOfMonth(new Date(key)).getTime() === month,
    );
    const picked = this.pickedDay();
    if (picked !== null && startOfMonth(new Date(picked)).getTime() === month) return picked;
    const today = this.today;
    return inMonth.find((key) => key >= today) ?? inMonth[0] ?? null;
  });

  /** Calendar cells from Monday through Sunday. Null marks empty cells before the first day. */
  protected readonly calendar = computed<(CalendarDay | null)[]>(() => {
    const first = this.month();
    const length = new Date(Date.UTC(first.getUTCFullYear(), first.getUTCMonth() + 1, 0)).getUTCDate();
    const days = Array.from({ length }, (_, offset) => this.calendarDay(addDays(first, offset)));
    return [...Array<null>((first.getUTCDay() + 6) % 7).fill(null), ...days];
  });

  protected readonly week = computed(() =>
    startOfWeek(new Date(this.selectedDay() ?? Math.max(this.today, this.month().getTime()))),
  );
  protected readonly weekDays = computed(() =>
    Array.from({ length: 7 }, (_, offset) => this.calendarDay(addDays(this.week(), offset))),
  );

  protected readonly canGoBack = computed(() => {
    const firstWeek = startOfWeek(new Date(this.today));
    return this.calendarView() === 'month'
      ? this.month() > startOfMonth(firstWeek)
      : this.week() > firstWeek;
  });

  protected readonly canGoForward = computed(() => {
    const last = this.sessionDays().at(-1);
    if (last === undefined) return false;

    return this.calendarView() === 'month'
      ? this.month() < startOfMonth(new Date(last))
      : this.week() < startOfWeek(new Date(last));
  });

  private calendarDay(date: Date): CalendarDay {
    const key = date.getTime();
    const sessions = this.sessionsByDay().get(key) ?? [];
    const full = sessions.length > 0 && sessions.every(
      (session) => session.status !== 'Cancelled' && !this.sessionStarted(session) && session.remainingPlaces <= 0,
    );
    return {
      key,
      date,
      sessions,
      empty: sessions.length === 0,
      full,
      unavailable: !full && sessions.length > 0 && sessions.every(
        (session) => session.status === 'Cancelled' || this.sessionStarted(session) || session.remainingPlaces <= 0,
      ),
    };
  }

  protected readonly daySessions = computed(
    () => this.sessionsByDay().get(this.selectedDay() ?? -1) ?? [],
  );

  /** Shows details for one session below the schedule, defaulting to the first of the day. */
  protected readonly shownSessions = computed(() => {
    const sessions = this.daySessions();
    const picked = sessions.find((s) => s.id === this.pickedSessionId()) ?? sessions[0];
    return picked ? [picked] : [];
  });

  async ngOnInit(): Promise<void> {
    if (!this.accountApi.current()) {
      // The public schedule remains available while the cookie session is checked.
      this.accountApi.session().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        error: () => undefined,
      });
    }

    const requestedActivity = this.route.snapshot.queryParamMap.get('activite');
    const activity = this.activities.find((a) => a === requestedActivity);
    if (activity) this.activity.set(activity);

    try {
      this.sessions.set(await firstValueFrom(this.scheduleApi.getSchedule()));
      this.showRequestedSession();
    } catch {
      this.error.set("Impossible de charger l'horaire. Réessayez dans un instant.");
    } finally {
      this.loading.set(false);
    }
  }

  /** `?seance=ID` opens that session's activity, month and day, for example after paying for it. */
  private showRequestedSession(): void {
    const id = Number(this.route.snapshot.queryParamMap.get('seance'));
    const session = this.sessions().find((s) => s.id === id);
    if (!session) return;

    this.activity.set(session.activityType);
    this.pickSession(session);
  }

  protected async book(session: ScheduleSession): Promise<void> {
    if (this.bookingId() !== null) return;

    if (!session.needsSubscriptionChoice) {
      await this.submitBooking(session.id);
      return;
    }

    this.bookingId.set(session.id);
    this.bookingFeedback.set(null);
    try {
      const choice = await firstValueFrom(this.scheduleApi.getBookingOptions(session.id));
      this.chosenSubscriptionId.set(choice.options[0]?.subscriptionId ?? null);
      this.subscriptionChoice.set({ ...choice, session });
    } catch (error) {
      this.showBookingError(session.id, error);
    } finally {
      this.bookingId.set(null);
    }
  }

  protected async bookWithSingleSession(session: ScheduleSession): Promise<void> {
    const subscriptionId = session.reusableSingleSessionId;
    if (this.bookingId() !== null || subscriptionId == null) return;

    await this.submitBooking(session.id, subscriptionId);
  }

  protected closeSubscriptionChoice(): void {
    this.subscriptionChoice.set(null);
  }

  protected async confirmSubscriptionChoice(): Promise<void> {
    const choice = this.subscriptionChoice();
    const subscriptionId = this.chosenSubscriptionId();
    if (!choice || subscriptionId === null) return;

    this.closeSubscriptionChoice();
    await this.submitBooking(choice.session.id, subscriptionId);
  }

  private async submitBooking(sessionId: number, subscriptionId?: number): Promise<void> {
    const activity = this.sessions().find((session) => session.id === sessionId)?.activityType;
    this.bookingId.set(sessionId);
    this.bookingFeedback.set(null);
    const usesSingleSession = subscriptionId !== undefined
      && this.sessions().some((session) => session.reusableSingleSessionId === subscriptionId);
    try {
      const booking: BookingResponse = await firstValueFrom(
        this.scheduleApi.book(sessionId, subscriptionId),
      );
      this.sessions.update((sessions) => sessions.map((session) =>
        session.id === booking.sessionId
          ? { ...session, remainingPlaces: booking.remainingPlaces, isBooked: true }
          : session,
      ));
      const credits = booking.remainingCredits;
      const confirmation = `Réservation confirmée avec « ${booking.planName} ».`;
      this.bookingFeedback.set({
        sessionId,
        text: usesSingleSession
          ? confirmation
          : `${confirmation} Il vous reste ${credits} séance${credits > 1 ? 's' : ''}` +
            `${activity ? ` ${activity}` : ''}.`,
        error: false,
      });
      await this.refreshAfterBooking();
    } catch (error) {
      this.showBookingError(sessionId, error);
      // The schedule may have changed, so the available choices may also have changed.
      await this.refreshAfterBooking();
    } finally {
      this.bookingId.set(null);
    }
  }

  private showBookingError(sessionId: number, error: unknown): void {
    this.bookingFeedback.set({
      sessionId,
      text: error instanceof HttpErrorResponse && error.status === 401
        ? 'Reconnectez-vous pour réserver une séance.'
        : error instanceof HttpErrorResponse && typeof error.error?.error === 'string'
          ? error.error.error
          : 'Impossible de réserver la séance. Réessayez dans un instant.',
      error: true,
    });
  }

  private async refreshAfterBooking(): Promise<void> {
    try {
      this.sessions.set(await firstValueFrom(this.scheduleApi.getSchedule()));
    } catch {
      this.bookingFeedback.update((feedback) => feedback && ({
        ...feedback,
        text: `${feedback.text} Rechargez l’horaire pour actualiser les autres séances.`,
      }));
    }
  }

  protected changePeriod(delta: number): void {
    if (delta < 0 ? !this.canGoBack() : !this.canGoForward()) return;

    if (this.calendarView() === 'month') {
      const month = this.month();
      this.pickedMonth.set(new Date(Date.UTC(month.getUTCFullYear(), month.getUTCMonth() + delta, 1)));
      this.pickedDay.set(null);
      this.pickedSessionId.set(null);
      return;
    }

    const week = addDays(this.week(), delta * 7);
    const start = week.getTime();
    const end = addDays(week, 7).getTime();
    const firstSessionDay = this.sessionDays().find((key) => key >= start && key < end);
    this.selectDate(new Date(firstSessionDay ?? start));
  }

  protected goToToday(): void {
    this.selectDate(new Date(this.today));
  }

  protected pickDay(day: CalendarDay): void {
    this.selectDate(day.date);
  }

  protected pickSession(session: ScheduleSession): void {
    this.selectDate(brusselsDay(new Date(session.startsAt)));
    this.pickedSessionId.set(session.id);
  }

  private selectDate(date: Date): void {
    this.pickedMonth.set(startOfMonth(date));
    this.pickedDay.set(date.getTime());
    this.pickedSessionId.set(null);
  }

  protected sessionTime(session: ScheduleSession): string {
    return SESSION_TIME_FORMATTER.format(new Date(session.startsAt));
  }

  protected sessionDay(session: ScheduleSession): Date {
    return brusselsDay(new Date(session.startsAt));
  }

  protected sessionStarted(session: ScheduleSession): boolean {
    return Date.parse(session.startsAt) <= Date.now();
  }

  protected sessionStatusLabel(session: ScheduleSession): string {
    if (session.status === 'Cancelled') return 'Annulée';
    if (this.isClient() && session.isBooked) return 'Déjà réservée';
    if (this.sessionStarted(session)) return 'Commencée';
    if (session.remainingPlaces <= 0) return 'Complète';

    return session.remainingPlaces === 1 ? '1 place libre' : `${session.remainingPlaces} places libres`;
  }

  protected viewParticipants(session: ScheduleSession): void {
    this.selectedSession.set(session);
    this.participantPendingRemoval.set(null);
    this.participantRemovalNotice.set('');
    void this.loadParticipants(session);
  }

  protected retryParticipants(): void {
    const session = this.selectedSession();
    if (session) void this.loadParticipants(session);
  }

  protected openAddClient(): void {
    this.addClientMode.set(true);
    this.additionNotice.set('');
    this.participantPendingRemoval.set(null);
    this.participantRemovalError.set('');
    this.participantRemovalNotice.set('');
    this.resetClientSearch();
  }

  protected canCancelSession(session: ScheduleSession): boolean {
    return (
      this.accountApi.current()?.role === 'Admin' &&
      session.status === 'Scheduled' &&
      Date.parse(session.startsAt) > Date.now()
    );
  }

  protected openCancelSession(session: ScheduleSession): void {
    this.cancellationSession.set(session);
    this.cancellationCompleted.set(false);
    this.cancellationReason.set('');
    this.cancellationError.set('');
    this.cancellationNotice.set('');
    void this.loadCancellationParticipants(session);
  }

  protected updateCancellationReason(event: Event): void {
    const input = event.target;
    if (!(input instanceof HTMLTextAreaElement)) return;
    this.cancellationReason.set(input.value);
    this.cancellationError.set('');
  }

  protected cancelSessionCancellation(): void {
    const dialog = this.cancellationDialog()?.nativeElement;
    if (dialog?.open) dialog.close();
    else this.clearCancellationDialog();
  }

  protected closeCancellationOnBackdrop(event: MouseEvent): void {
    if (this.cancellationLoading()) return;
    if (event.target === this.cancellationDialog()?.nativeElement) {
      this.cancelSessionCancellation();
    }
  }

  /** Escape must not close the dialog while the cancellation request is running. */
  protected preventCancellationCloseWhileLoading(event: Event): void {
    if (this.cancellationLoading()) event.preventDefault();
  }

  /** « 0 participant », « 1 participant », « 2 participants ». */
  protected participantCount(count: number): string {
    return `${count} participant${count > 1 ? 's' : ''}`;
  }

  protected onCancellationDialogClosed(): void {
    this.clearCancellationDialog();
  }

  protected retryCancellationParticipants(): void {
    const session = this.cancellationSession();
    if (session) void this.loadCancellationParticipants(session);
  }

  protected async confirmSessionCancellation(): Promise<void> {
    const session = this.cancellationSession();
    const reason = this.cancellationReason().trim();
    if (
      !session ||
      !reason ||
      this.cancellationParticipantsLoading() ||
      this.cancellationParticipantsError() ||
      this.cancellationLoading()
    ) {
      return;
    }

    const request = ++this.cancellationRequestSequence;
    const concerned = this.cancellationParticipants().length;
    this.cancellationLoading.set(true);
    this.cancellationError.set('');
    this.cancellationNotice.set('');
    this.cancellationNoticeIsError.set(false);
    try {
      await firstValueFrom(this.scheduleApi.cancelSession(session.id, { reason }));
      if (request !== this.cancellationRequestSequence) return;
      this.sessions.update((sessions) =>
        sessions.map((item) =>
          item.id === session.id
            ? { ...item, status: 'Cancelled', cancellationReason: reason }
            : item,
        ),
      );
      this.cancellationCompleted.set(true);
      this.cancellationReason.set('');
      this.cancellationNotice.set(
        concerned > 0
          ? `La séance a été annulée. ${this.participantCount(concerned)} prévenu${concerned > 1 ? 's' : ''}.`
          : 'La séance a été annulée.',
      );
      this.cancellationLoading.set(false);
      await this.refreshScheduleAfterCancellation(request);
    } catch (error) {
      if (request !== this.cancellationRequestSequence) return;
      await this.handleSessionCancellationError(error, request);
    } finally {
      if (request === this.cancellationRequestSequence) this.cancellationLoading.set(false);
    }
  }

  protected cancelAddClient(): void {
    this.addClientMode.set(false);
    this.resetClientSearch();
  }

  protected updateClientSearchQuery(event: Event): void {
    const input = event.target;
    if (!(input instanceof HTMLInputElement)) return;

    this.clientSearchQuery.set(input.value);
    this.clientSearchResults.set([]);
    this.selectedClient.set(null);
    this.clientSearchCompleted.set(false);
    this.clientSearchLoading.set(Boolean(input.value.trim()));
    this.clientSearchError.set('');
    this.clientAdditionError.set('');
    this.clientAdditionWarnings.set([]);
    this.confirmationPending.set(false);
    this.clientSearchTerms.next(input.value);
  }

  protected selectClient(client: ClientSearchResult): void {
    this.selectedClient.set(client);
    this.clientAdditionError.set('');
    this.confirmationPending.set(false);
    this.clientAdditionWarnings.set([]);
  }

  protected async addSelectedClient(confirmOverride = false): Promise<void> {
    const session = this.selectedSession();
    const client = this.selectedClient();
    if (!session || !client) return;

    this.clientAdditionLoading.set(true);
    this.clientAdditionError.set('');
    this.additionNotice.set('');
    try {
      await firstValueFrom(
        this.scheduleApi.addClientToSession(session.id, {
          clientId: client.id,
          confirmOverride,
        }),
      );
      this.confirmationPending.set(false);
      this.clientAdditionWarnings.set([]);
      this.additionNotice.set(`${client.firstName} ${client.lastName} a été ajouté à la séance.`);
      this.addClientMode.set(false);
      this.resetClientSearch();
      await Promise.all([this.loadParticipants(session), this.refreshScheduleAfterAddition()]);
    } catch (error) {
      this.handleClientAdditionError(error);
    } finally {
      this.clientAdditionLoading.set(false);
    }
  }

  protected canRemoveParticipant(
    session: ScheduleSession,
    participant: SessionParticipant,
  ): boolean {
    return (
      this.canRemoveClientFromSession() &&
      session.status === 'Scheduled' &&
      Date.parse(session.startsAt) > Date.now() &&
      participant.status === 'Confirmed'
    );
  }

  protected requestParticipantRemoval(participant: SessionParticipant): void {
    const session = this.selectedSession();
    if (!session || !this.canRemoveParticipant(session, participant)) return;

    this.addClientMode.set(false);
    this.resetClientSearch();
    this.participantPendingRemoval.set(participant);
    this.participantRemovalError.set('');
    this.participantRemovalNotice.set('');
  }

  protected cancelParticipantRemoval(): void {
    this.participantPendingRemoval.set(null);
    this.participantRemovalError.set('');
  }

  protected async confirmParticipantRemoval(): Promise<void> {
    const session = this.selectedSession();
    const participant = this.participantPendingRemoval();
    if (!session || !participant || this.participantRemovalLoading()) return;

    this.participantRemovalLoading.set(true);
    this.participantRemovalError.set('');
    this.participantRemovalNotice.set('');
    try {
      await firstValueFrom(
        this.scheduleApi.removeClientFromSession(session.id, participant.clientId),
      );
      this.participantPendingRemoval.set(null);
      this.participantRemovalNotice.set(
        `${participant.firstName} ${participant.lastName} a été retiré; un crédit a été restitué.`,
      );
      await Promise.all([
        this.loadParticipants(session),
        this.refreshScheduleAfterParticipantRemoval(),
      ]);
    } catch (error) {
      this.handleParticipantRemovalError(error);
    } finally {
      this.participantRemovalLoading.set(false);
    }
  }

  protected async updateAttendance(
    participant: SessionParticipant,
    status: AttendanceStatus,
  ): Promise<void> {
    const session = this.selectedSession();
    if (!session || !this.canUpdateAttendance() || this.attendanceUpdating()) return;

    this.attendanceError.set('');
    this.attendanceUpdating.set(true);

    try {
      await firstValueFrom(
        this.scheduleApi.updateAttendance(session.id, participant.clientId, status),
      );
      if (this.selectedSession()?.id === session.id) {
        this.participants.update((participants) =>
          participants.map((current) =>
            current.clientId === participant.clientId ? { ...current, status } : current,
          ),
        );
      }
    } catch (error) {
      if (this.selectedSession()?.id === session.id) {
        const body = error instanceof HttpErrorResponse ? error.error : null;
        this.attendanceError.set(
          body?.code === 'attendance_not_allowed_for_future_session'
            ? 'Les présences ne peuvent être enregistrées que le jour de la séance ou après.'
            : 'Le statut de présence n’a pas pu être enregistré. Réessayez.',
        );
      }
    } finally {
      this.attendanceUpdating.set(false);
    }
  }

  protected canUpdateAttendance(): boolean {
    const session = this.selectedSession();
    return (
      session !== null &&
      brusselsDay(new Date(session.startsAt)) <= brusselsDay(new Date())
    );
  }

  protected closeParticipants(): void {
    const dialog = this.participantsDialog()?.nativeElement;
    if (dialog?.open) dialog.close();
    else this.clearParticipantsDialog();
  }

  protected closeOnBackdrop(event: MouseEvent): void {
    if (event.target === this.participantsDialog()?.nativeElement) {
      this.closeParticipants();
    }
  }

  protected onParticipantsDialogClosed(): void {
    this.clearParticipantsDialog();
  }

  protected remainingPlaces(session: ScheduleSession): number {
    return Math.max(session.maxParticipants - this.participants().length, 0);
  }

  protected scheduleRemainingPlaces(session: ScheduleSession): number {
    return Math.max(session.remainingPlaces, 0);
  }

  protected subscriptionStatusLabel(status: string): string {
    return SUBSCRIPTION_STATUS_LABELS[status] ?? status;
  }

  protected attendanceStatusLabel(status: string): string {
    return ATTENDANCE_STATUS_LABELS[status] ?? status;
  }

  private async loadParticipants(session: ScheduleSession): Promise<void> {
    const requestId = ++this.requestSequence;
    this.participants.set([]);
    this.participantsError.set('');
    this.participantsLoading.set(true);

    try {
      const participants = await firstValueFrom(this.scheduleApi.getParticipants(session.id));
      if (requestId === this.requestSequence) this.participants.set(participants);
    } catch (error) {
      if (requestId === this.requestSequence) {
        this.participantsError.set(
          error instanceof HttpErrorResponse && error.status === 404
            ? 'Cette séance est introuvable.'
            : 'Les participants n’ont pas pu être chargés. Réessayez dans un instant.',
        );
      }
    } finally {
      if (requestId === this.requestSequence) this.participantsLoading.set(false);
    }
  }

  private async loadCancellationParticipants(session: ScheduleSession): Promise<void> {
    const requestId = ++this.cancellationParticipantRequestSequence;
    this.cancellationParticipants.set([]);
    this.cancellationParticipantsError.set('');
    this.cancellationParticipantsLoading.set(true);

    try {
      const participants = await firstValueFrom(this.scheduleApi.getParticipants(session.id));
      if (requestId === this.cancellationParticipantRequestSequence) {
        this.cancellationParticipants.set(participants);
      }
    } catch (error) {
      if (requestId === this.cancellationParticipantRequestSequence) {
        this.cancellationParticipantsError.set(
          error instanceof HttpErrorResponse && error.status === 404
            ? 'Cette séance est introuvable.'
            : 'Le nombre de participants n’a pas pu être chargé. Réessayez.',
        );
      }
    } finally {
      if (requestId === this.cancellationParticipantRequestSequence) {
        this.cancellationParticipantsLoading.set(false);
      }
    }
  }

  private async refreshScheduleAfterAddition(): Promise<void> {
    try {
      this.sessions.set(await firstValueFrom(this.scheduleApi.getSchedule()));
    } catch {
      this.additionNotice.set(
        'Le client a été ajouté, mais le nombre de places n’a pas pu être actualisé.',
      );
    }
  }

  private async refreshScheduleAfterCancellation(request: number): Promise<void> {
    try {
      const sessions = await firstValueFrom(this.scheduleApi.getSchedule());
      this.sessions.set(sessions);
    } catch {
      if (request === this.cancellationRequestSequence && !this.cancellationNoticeIsError()) {
        this.cancellationNotice.set(
          'La séance a été annulée, mais l’horaire n’a pas pu être actualisé.',
        );
      }
    }
  }

  private async refreshScheduleAfterParticipantRemoval(): Promise<void> {
    try {
      this.sessions.set(await firstValueFrom(this.scheduleApi.getSchedule()));
    } catch {
      this.participantRemovalNotice.set(
        'Le client a été retiré, mais les places restantes n’ont pas pu être actualisées.',
      );
    }
  }

  private handleParticipantRemovalError(error: unknown): void {
    if (!(error instanceof HttpErrorResponse)) {
      this.participantRemovalError.set('Le retrait du participant a échoué. Réessayez.');
      return;
    }

    const body = error.error as { code?: unknown };
    const code = typeof body?.code === 'string' ? body.code : '';
    this.participantRemovalError.set(
      code === 'attendance_already_recorded'
        ? 'Une présence ou une absence a déjà été enregistrée pour ce participant.'
        : code === 'reservation_already_cancelled'
          ? 'Cette réservation est déjà annulée.'
          : code === 'session_unavailable'
            ? 'La séance est annulée ou a déjà commencé.'
            : error.status === 401 || error.status === 403
              ? 'Vous n’êtes pas autorisé à retirer ce participant.'
              : error.status === 404
                ? 'Le participant ou la réservation est introuvable.'
                : 'Le retrait du participant a échoué. Réessayez.',
    );
  }

  /**
   * A session already cancelled or started cannot be cancelled again: the schedule is reloaded and the form
   * gives way to the message. Other errors stay under the form so the admin can try again.
   */
  private async handleSessionCancellationError(error: unknown, request: number): Promise<void> {
    if (!(error instanceof HttpErrorResponse)) {
      this.cancellationError.set('L’annulation de la séance a échoué. Réessayez.');
      return;
    }

    const body = error.error as { code?: unknown };
    const code = typeof body?.code === 'string' ? body.code : '';
    if (code === 'session_started' || code === 'session_already_cancelled') {
      this.cancellationCompleted.set(true);
      this.cancellationNoticeIsError.set(true);
      this.cancellationNotice.set(
        code === 'session_started'
          ? 'Cette séance a déjà commencé et ne peut pas être annulée.'
          : 'Cette séance est déjà annulée.',
      );
      this.cancellationLoading.set(false);
      await this.refreshScheduleAfterCancellation(request);
      return;
    }

    this.cancellationError.set(
      code === 'session_started'
        ? 'Cette séance a déjà commencé et ne peut pas être annulée.'
        : code === 'session_already_cancelled'
          ? 'Cette séance est déjà annulée.'
          : error.status === 401 || error.status === 403
            ? 'Vous n’êtes pas autorisé à annuler cette séance.'
            : error.status === 404
              ? 'Cette séance est introuvable.'
              : code === 'invalid_cancellation_reason'
                ? 'Saisissez un motif de 255 caractères maximum.'
                : 'L’annulation de la séance a échoué. Réessayez.',
    );
  }

  private handleClientAdditionError(error: unknown): void {
    if (!(error instanceof HttpErrorResponse)) {
      this.clientAdditionError.set('L’ajout du client a échoué. Réessayez.');
      return;
    }

    const body = error.error as { code?: unknown; warnings?: unknown };
    const code = typeof body?.code === 'string' ? body.code : '';
    if (code === 'confirmation_required') {
      this.clientAdditionWarnings.set(
        Array.isArray(body.warnings)
          ? body.warnings.filter((warning): warning is string => typeof warning === 'string')
          : [],
      );
      this.confirmationPending.set(true);
      return;
    }

    this.confirmationPending.set(false);
    this.clientAdditionError.set(
      code === 'subscription_required'
        ? 'Ajout impossible : aucun abonnement valide ne peut être associé à cette réservation.'
        : code === 'already_reserved'
          ? 'Ce client est déjà inscrit à cette séance.'
          : code === 'session_unavailable'
            ? 'Cette séance est annulée ou a déjà commencé.'
            : error.status === 401 || error.status === 403
              ? 'Vous n’êtes pas autorisé à ajouter un client à cette séance.'
              : error.status === 404
                ? 'Le client ou la séance est introuvable.'
                : 'L’ajout du client a échoué. Réessayez.',
    );
  }

  private clientSearchErrorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403)) {
      return 'Vous n’êtes pas autorisé à rechercher des clients.';
    }
    return 'La recherche des clients a échoué. Réessayez.';
  }

  private resetClientSearch(): void {
    this.clientSearchQuery.set('');
    this.clientSearchTerms.next('');
    this.clientSearchResults.set([]);
    this.selectedClient.set(null);
    this.clientSearchLoading.set(false);
    this.clientSearchCompleted.set(false);
    this.clientSearchError.set('');
    this.clientAdditionLoading.set(false);
    this.clientAdditionError.set('');
    this.clientAdditionWarnings.set([]);
    this.confirmationPending.set(false);
  }

  private clearParticipantsDialog(): void {
    this.requestSequence++;
    this.selectedSession.set(null);
    this.participants.set([]);
    this.participantsLoading.set(false);
    this.participantsError.set('');
    this.addClientMode.set(false);
    this.additionNotice.set('');
    this.participantPendingRemoval.set(null);
    this.participantRemovalLoading.set(false);
    this.participantRemovalError.set('');
    this.participantRemovalNotice.set('');
    this.resetClientSearch();
  }

  private clearCancellationDialog(): void {
    this.cancellationParticipantRequestSequence++;
    this.cancellationRequestSequence++;
    this.cancellationNoticeIsError.set(false);
    this.cancellationSession.set(null);
    this.cancellationParticipants.set([]);
    this.cancellationParticipantsLoading.set(false);
    this.cancellationParticipantsError.set('');
    this.cancellationCompleted.set(false);
    this.cancellationReason.set('');
    this.cancellationLoading.set(false);
    this.cancellationError.set('');
    this.cancellationNotice.set('');
    this.attendanceError.set('');
  }
}
