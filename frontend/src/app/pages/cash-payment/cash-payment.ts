import { CurrencyPipe, DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { ScheduleApi, ScheduleSession } from '../../core/schedule-api.service';
import { Subscription, SubscriptionApi } from '../../core/subscription-api.service';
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

/** Paiement au comptoir (cash ou carte) : les formules disponibles, toutes activités confondues. */
@Component({
  imports: [CurrencyPipe, DatePipe, RouterLink],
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
  /** Abonnements que le client a déjà. */
  private readonly current = signal<Subscription[]>([]);
  private readonly sessions = signal<ScheduleSession[]>([]);
  /** Dans l'ordre d'ajout, qui est aussi celui des abonnements ; une formule peut y revenir. */
  protected readonly selected = signal<ActivityPlan[]>([]);
  /** Jour choisi pour les séances uniques, par position dans `selected`. */
  private readonly oneOffDates = signal<(string | undefined)[]>([]);
  /** Séance à réserver pour les séances uniques, par position dans `selected`. */
  private readonly oneOffSessionIds = signal<(number | undefined)[]>([]);
  protected readonly lines = computed(() =>
    orderLines(this.selected(), this.current(), this.plans(), this.today, this.oneOffDates()),
  );
  /** Chaque séance unique doit avoir une séance qui a encore une place. */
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
    for (const plan of this.plans()) {
      groups.set(plan.activityType, [...(groups.get(plan.activityType) ?? []), plan]);
    }
    return [...groups].map(([name, plans]) => ({ name, plans }));
  });

  /** Carte sur le terminal ; sinon cash. */
  protected readonly byCard = signal(false);

  /** Mot à recopier pour débloquer l'enregistrement. */
  protected readonly confirmation = signal('');
  protected readonly confirmed = computed(() => this.confirmation().trim() === 'VALIDER');
  protected readonly saving = signal(false);
  protected readonly saved = signal(false);
  protected readonly saveError = signal('');

  ngOnInit(): void {
    forkJoin({
      plans: this.planApi.getAllPlans(),
      current: this.subscriptionApi.getForClient(this.clientId),
      sessions: this.scheduleApi.getSchedule(),
    }).subscribe({
      next: ({ plans, current, sessions }) => {
        this.sessions.set(sessions);
        this.plans.set(plans);
        this.current.set(current);
        this.loading.set(false);
      },
      error: () => {
        this.error.set('Impossible de charger les formules. Réessaie dans un instant.');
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

  /** Retire le dernier ajout de cette formule. */
  protected remove(plan: ActivityPlan): void {
    const index = this.selected().lastIndexOf(plan);
    if (index < 0) return;
    this.resetConfirmation();
    const others = <T>(items: T[]) => items.filter((_, position) => position !== index);
    // Les dates et les séances suivent leur ligne.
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
    // L'heure choisie appartenait à l'ancien jour.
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

  /** Séances à venir de l'activité, le jour de la ligne. */
  protected sessionsFor(line: OrderLine): ScheduleSession[] {
    const now = Date.now();
    return this.sessions().filter(
      (session) =>
        session.activityType === line.plan.activityType &&
        session.status === 'Scheduled' &&
        Date.parse(session.startsAt) > now &&
        brusselsDay.format(new Date(session.startsAt)) === line.startDate,
    );
  }

  /** Complète, ou déjà prise par une autre ligne de la commande. */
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
          // La vente suivante repart du mode par défaut.
          this.byCard.set(false);
          this.saving.set(false);
          this.saved.set(true);
          // Les dates de la commande suivante tiennent compte de ces abonnements.
          this.subscriptionApi.getForClient(this.clientId).subscribe({
            next: (current) => this.current.set(current),
            error: () =>
              this.error.set('Paiement enregistré. Recharge la page avant une autre vente.'),
          });
          this.refreshSessions();
        },
        error: (error: HttpErrorResponse) => {
          this.saving.set(false);
          this.saveError.set(
            SALE_ERRORS[error.error?.code] ??
              'L’enregistrement n’a pas pu être confirmé. Vérifie les abonnements du client avant de réessayer.',
          );
          this.refreshSessions();
        },
      });
  }

  /** Les places restantes ont pu changer. */
  private refreshSessions(): void {
    this.scheduleApi.getSchedule().subscribe({
      next: (sessions) => this.sessions.set(sessions),
      error: () => this.error.set('Impossible d’actualiser les places. Recharge la page.'),
    });
  }

  /** La confirmation vaut pour la commande affichée : la modifier l'annule. */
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
}
