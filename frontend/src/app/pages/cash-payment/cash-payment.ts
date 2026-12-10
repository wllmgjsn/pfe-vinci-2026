import { CurrencyPipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { ScheduleApi, ScheduleSession } from '../../core/schedule-api.service';
import { SubscriptionApi } from '../../core/subscription-api.service';
import { ActivityPlan, SubscriptionPlanApi } from '../../core/subscription-plan-api.service';
import { OrderLine, orderLines } from './order-dates';

const brusselsDay = new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Brussels' });
const brusselsTime = new Intl.DateTimeFormat('fr-BE', {
  timeZone: 'Europe/Brussels',
  hour: '2-digit',
  minute: '2-digit',
});

const SALE_ERRORS: Record<string, string> = {
  session_full: 'Une séance choisie est complète. Rien n’a été enregistré.',
  already_booked: 'Le client est déjà inscrit à une séance choisie. Rien n’a été enregistré.',
  invalid_sessions: 'Une séance choisie n’est plus disponible. Rien n’a été enregistré.',
};

/** Counter payment by cash or card. Lists available plans across all activities. */
@Component({
  imports: [CurrencyPipe, RouterLink],
  templateUrl: './cash-payment.html',
  styleUrl: './cash-payment.css',
})
export class CashPayment implements OnInit {
  private readonly planApi = inject(SubscriptionPlanApi);
  private readonly subscriptionApi = inject(SubscriptionApi);
  private readonly scheduleApi = inject(ScheduleApi);
  protected readonly today = brusselsDay.format(new Date());

  protected readonly clientId = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));
  protected readonly plans = signal<ActivityPlan[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal('');
  private readonly sessions = signal<ScheduleSession[]>([]);
  /** Uses insertion order, which also determines subscription order. A plan may appear more than once. */
  protected readonly selected = signal<ActivityPlan[]>([]);
  /** Selected day for one-off sessions, indexed by position in `selected`. */
  private readonly oneOffDates = signal<(string | undefined)[]>([]);
  /** Session to book for each one-off, indexed by position in `selected`. */
  private readonly oneOffSessionIds = signal<(number | undefined)[]>([]);
  protected readonly lines = computed(() =>
    orderLines(this.selected(), this.today, this.oneOffDates()),
  );
  /** Each one-off needs a session with at least one place available. */
  protected readonly sessionsChosen = computed(() =>
    this.lines().every(
      (line, index) => line.plan.validityDuration !== 0 || this.chosenSession(line, index) !== null,
    ),
  );
  protected readonly total = computed(() =>
    this.selected().reduce((sum, plan) => sum + plan.price, 0),
  );

  protected readonly activities = computed(() => {
    const groups = new Map<string, ActivityPlan[]>();
    const mixedPlans: ActivityPlan[] = [];
    for (const plan of this.plans()) {
      if (plan.secondaryActivityType) {
        mixedPlans.push(plan);
      } else {
        groups.set(plan.activityType, [...(groups.get(plan.activityType) ?? []), plan]);
      }
    }
    const activities = [...groups].map(([name, plans]) => ({ name, plans }));
    return mixedPlans.length ? [...activities, { name: 'Packs mixtes', plans: mixedPlans }] : activities;
  });

  /** Card payment uses the terminal. The alternative is cash. */
  protected readonly byCard = signal(false);

  /** Word to copy to enable saving. */
  protected readonly confirmation = signal('');
  protected readonly confirmed = computed(() => this.confirmation().trim() === 'VALIDER');
  protected readonly saving = signal(false);
  protected readonly saved = signal(false);
  protected readonly saveError = signal('');

  ngOnInit(): void {
    forkJoin({
      plans: this.planApi.getAllPlans(),
      sessions: this.scheduleApi.getSchedule(),
    }).subscribe({
      next: ({ plans, sessions }) => {
        this.sessions.set(sessions);
        this.plans.set(plans);
        this.loading.set(false);
      },
      error: () => {
        this.error.set('Impossible de charger les formules. Réessayez dans un instant.');
        this.loading.set(false);
      },
    });
  }

  protected quantity(plan: ActivityPlan): number {
    return this.selected().filter((item) => item === plan).length;
  }

  protected add(plan: ActivityPlan): void {
    this.resetConfirmation();
    this.selected.update((selected) => [...selected, plan]);
  }

  protected setByCard(byCard: boolean): void {
    this.resetConfirmation();
    this.byCard.set(byCard);
  }

  /** Removes the most recently added instance of this plan. */
  protected remove(plan: ActivityPlan): void {
    const index = this.selected().lastIndexOf(plan);
    if (index < 0) return;
    this.resetConfirmation();
    const others = <T>(items: T[]) => items.filter((_, position) => position !== index);
    // Dates and sessions stay with their order line.
    this.oneOffDates.update((dates) => others(Array.from(this.selected(), (_, i) => dates[i])));
    this.oneOffSessionIds.update((ids) => others(Array.from(this.selected(), (_, i) => ids[i])));
    this.selected.update(others);
  }

  protected setOneOffDate(index: number, date: string): void {
    this.resetConfirmation();
    this.oneOffDates.update((dates) => {
      const next = [...dates];
      next[index] = date;
      return next;
    });
    // The selected time belonged to the previous day.
    this.setOneOffSession(index, undefined);
  }

  protected setOneOffSession(index: number, sessionId: number | undefined): void {
    this.resetConfirmation();
    this.oneOffSessionIds.update((ids) => {
      const next = [...ids];
      next[index] = sessionId;
      return next;
    });
  }

  /** Upcoming sessions for the activity on the order line's date. */
  protected sessionsFor(line: OrderLine): ScheduleSession[] {
    const now = Date.now();
    return this.sessions().filter(
      (session) =>
        session.activityType === line.plan.activityType &&
        session.status === 'Scheduled' &&
        Date.parse(session.startsAt) > now &&
        brusselsDay.format(new Date(session.startsAt)) === line.date,
    );
  }

  /** The session is full or already selected on another order line. */
  protected unavailable(session: ScheduleSession, index: number): boolean {
    return (
      session.remainingPlaces <= 0 ||
      this.oneOffSessionIds().some((id, position) => position !== index && id === session.id)
    );
  }

  protected hasPlace(sessions: ScheduleSession[], index: number): boolean {
    return sessions.some((session) => !this.unavailable(session, index));
  }

  protected chosenSession(line: OrderLine, index: number): number | null {
    const id = this.oneOffSessionIds()[index];
    const session = this.sessionsFor(line).find((item) => item.id === id);
    return session && !this.unavailable(session, index) ? session.id : null;
  }

  protected sessionLabel(session: ScheduleSession): string {
    const places =
      session.remainingPlaces <= 0
        ? 'complet'
        : `${session.remainingPlaces} ${session.remainingPlaces === 1 ? 'place' : 'places'}`;
    return `${brusselsTime.format(new Date(session.startsAt))} (${places})`;
  }

  protected submit(): void {
    if (!this.confirmed() || !this.sessionsChosen() || this.saving() || !this.selected().length) return;
    this.saving.set(true);
    this.saveError.set('');
    const planIds = this.selected().map((plan) => plan.id);
    const paymentMethod = this.byCard() ? 'Card' : 'Cash';
    const sessionIds = this.lines().flatMap((line, index) =>
      line.plan.validityDuration === 0 ? [this.chosenSession(line, index)!] : [],
    );
    this.subscriptionApi
      .sellAtCounter(this.clientId, planIds, paymentMethod, sessionIds)
      .subscribe({
        next: () => {
          this.selected.set([]);
          this.oneOffDates.set([]);
          this.oneOffSessionIds.set([]);
          this.confirmation.set('');
          // The next sale starts in the default payment mode.
          this.byCard.set(false);
          this.saving.set(false);
          this.saved.set(true);
          this.refreshSessions();
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.saveError.set(
            SALE_ERRORS[error.error?.code] ??
              'L’enregistrement n’a pas pu être confirmé. Vérifiez les abonnements du client avant de réessayer.',
          );
          this.refreshSessions();
        },
      });
  }

  /** Available places may have changed. */
  private refreshSessions(): void {
    this.scheduleApi.getSchedule().subscribe({
      next: (sessions) => this.sessions.set(sessions),
      error: () => this.error.set('Impossible d’actualiser les places. Rechargez la page.'),
    });
  }

  /** Confirmation applies to the order shown. Editing the order invalidates it. */
  private resetConfirmation(): void {
    this.confirmation.set('');
    this.saved.set(false);
    this.saveError.set('');
  }

  protected validityLabel(plan: ActivityPlan): string {
    if (plan.validityDuration === 0) return 'Le jour de la séance';
    if (plan.durationUnit === 'Month') return `${plan.validityDuration} mois`;
    return `${plan.validityDuration} ${plan.validityDuration === 1 ? 'semaine' : 'semaines'}`;
  }

  protected allocationLabel(plan: ActivityPlan): string | null {
    if (!plan.secondaryActivityType) return null;
    const secondaryCount = plan.secondarySessionCount ?? 0;
    return `${plan.sessionCount - secondaryCount} ${plan.activityType} + ${secondaryCount} ${plan.secondaryActivityType}`;
  }

  protected activityLabel(plan: ActivityPlan): string {
    return plan.secondaryActivityType
      ? `${plan.activityType} + ${plan.secondaryActivityType}`
      : plan.activityType;
  }
}
