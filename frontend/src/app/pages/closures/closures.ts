import { DatePipe, formatDate } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, ElementRef, inject, LOCALE_ID, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Closure, ClosureApi, SaveClosureResponse } from '../../core/closure-api.service';
import { Activity } from '../../core/schedule-api.service';
import { Ui } from '../../core/ui.service';
import {
  ACTIVITIES,
  addDays,
  byActivity,
  CalendarView,
  closureLabel,
  ClosureSelection,
  dateKey,
  isPast,
  MergedClosure,
  mergeClosures,
  MOBILE_QUERY,
  parseDate,
  shortRange,
  todayKey,
} from '../../shared/closures/closure-calendar';
import { ClosureChip } from '../../shared/closures/closure-chip';
import { ClosureIcon } from '../../shared/closures/closure-icon';
import { ClosureActionEvent, ClosureMenu } from '../../shared/closures/closure-menu';
import { ClosureTarget, themeOf } from '../../shared/closures/closure-theme';
import { DayMark } from '../../shared/closures/day-mark';
import { BlockedRange, DateRange, RangeCalendar } from '../../shared/range-calendar/range-calendar';
import { ClosureMonth, DayClick } from './closure-month/closure-month';
import { ClosureQuarter } from './closure-quarter/closure-quarter';
import { ClosureYear } from './closure-year/closure-year';

/** Fermetures d'un même motif (casse et espaces ignorés), avec leur période globale. */
interface ClosureGroup {
  key: string;
  reason: string;
  startDate: string;
  endDate: string;
  rows: MergedClosure[];
}

/** Menu ouvert sur un jour, une étiquette ou une ligne de liste, avec l'élément qui l'a ouvert. */
interface OpenMenu {
  closures: Closure[];
  trigger: HTMLElement;
  top: number;
  left: number;
}

const MENU_WIDTH = 240;

function normalizeReason(reason: string): string {
  return reason.trim().replace(/\s+/g, ' ').toLocaleLowerCase('fr');
}

function firstOfMonth(date: Date): Date {
  return new Date(date.getFullYear(), date.getMonth(), 1);
}

/** UC15, UC29, UC30, UC42 : calendrier des fermetures du centre ou d'une activité. */
@Component({
  selector: 'app-closures',
  imports: [
    DatePipe,
    FormsModule,
    RangeCalendar,
    ClosureChip,
    ClosureIcon,
    ClosureMenu,
    DayMark,
    ClosureMonth,
    ClosureQuarter,
    ClosureYear,
  ],
  templateUrl: './closures.html',
  styleUrl: './closures.css',
  host: {
    '(document:click)': 'closeMenu()',
    '(document:keydown.escape)': 'closeMenu(true)',
    '(window:resize)': 'closeMenu()',
    '(window:scroll)': 'closeMenu()',
  },
})
export class Closures {
  private readonly closureApi = inject(ClosureApi);
  private readonly ui = inject(Ui);
  private readonly locale = inject(LOCALE_ID);
  private readonly formDialog = viewChild.required<ElementRef<HTMLDialogElement>>('formDialog');

  private readonly currentYear = new Date().getFullYear();
  private readonly loadedYears = new Map<number, Closure[]>();

  protected readonly activities = ACTIVITIES;
  /** Choix unique en modification : tout le centre (null) ou une activité. */
  protected readonly editScopes: (Activity | null)[] = [null, ...ACTIVITIES];
  protected readonly views: { id: CalendarView; label: string }[] = [
    { id: 'month', label: 'Mois' },
    { id: 'quarter', label: 'Trimestre' },
    { id: 'year', label: 'Année' },
  ];
  protected readonly isPast = isPast;
  protected readonly todayIso = todayKey();

  protected readonly view = signal<CalendarView>('month');
  /** Premier jour du mois de référence de la période affichée. */
  protected readonly anchor = signal(firstOfMonth(new Date()));
  /** Année du mini-calendrier du formulaire. */
  protected readonly year = signal(this.currentYear);
  /** Mois sur lequel s'ouvre le mini-calendrier du formulaire quand aucune date n'est choisie. */
  protected readonly formMonth = signal<string | null>(null);
  /** Fermetures de toutes les années chargées. */
  protected readonly closures = signal<Closure[]>([]);
  protected readonly loading = signal(true);
  protected readonly pending = signal(false);
  protected readonly editingId = signal<number | null>(null);
  protected readonly formError = signal('');
  protected readonly formOpen = signal(false);
  /** Création : activités cochées. */
  protected readonly formActivities = signal<Activity[]>(ACTIVITIES);
  /** Modification : activité de la fermeture, null = tout le centre. */
  protected readonly formActivity = signal<Activity | null>(null);
  protected readonly openMenu = signal<OpenMenu | null>(null);
  /** Mobile : jour touché dans la vue Mois. */
  protected readonly selectedDay = signal<string | null>(null);
  protected readonly listOpen = signal(false);

  protected range: DateRange = { start: null, end: null };
  protected reason = '';

  protected readonly periodStart = computed(() => {
    const anchor = this.anchor();
    switch (this.view()) {
      case 'month':
        return anchor;
      case 'quarter':
        return new Date(anchor.getFullYear(), anchor.getMonth() - (anchor.getMonth() % 3), 1);
      case 'year':
        return new Date(anchor.getFullYear(), 0, 1);
    }
  });

  protected readonly periodEnd = computed(() => {
    const start = this.periodStart();
    const months = { month: 1, quarter: 3, year: 12 }[this.view()];
    return new Date(start.getFullYear(), start.getMonth() + months, 0);
  });

  protected readonly quarterMonths = computed(() => {
    const start = this.periodStart();
    return [0, 1, 2].map((i) => new Date(start.getFullYear(), start.getMonth() + i, 1));
  });

  protected readonly periodLabel = computed(() => {
    const start = this.periodStart();
    switch (this.view()) {
      case 'month':
        return formatDate(start, 'MMMM y', this.locale);
      case 'quarter':
        return `${formatDate(start, 'MMMM', this.locale)} – ${formatDate(this.periodEnd(), 'MMMM y', this.locale)}`;
      case 'year':
        return String(start.getFullYear());
    }
  });

  protected readonly isCurrentPeriod = computed(() => {
    const today = todayKey();
    return dateKey(this.periodStart()) <= today && today <= dateKey(this.periodEnd());
  });

  /** Fermetures qui touchent la période affichée, pour la liste. */
  protected readonly visibleClosures = computed(() => {
    const start = dateKey(this.periodStart());
    const end = dateKey(this.periodEnd());
    return this.closures().filter((c) => c.startDate <= end && c.endDate >= start);
  });

  /** Années à charger : celles de la grille affichée, jours débordants compris. */
  private readonly visibleYears = computed(() => {
    const first = addDays(this.periodStart(), -7).getFullYear();
    const last = addDays(this.periodEnd(), 7).getFullYear();
    return Array.from({ length: last - first + 1 }, (_, i) => first + i);
  });

  protected readonly dayItems = computed(() => {
    const day = this.selectedDay();
    return day ? mergeClosures(this.closures().filter((c) => c.startDate <= day && day <= c.endDate)) : [];
  });

  /** Activités fermées par le formulaire ; null = tout le centre. */
  protected readonly scope = computed<Activity[] | null>(() => {
    if (this.editingId() !== null) {
      const activity = this.formActivity();
      return activity ? [activity] : null;
    }
    const checked = this.formActivities();
    return checked.length === ACTIVITIES.length ? null : checked;
  });

  protected readonly scopeHint = computed(() => {
    const checked = this.formActivities();
    if (checked.length === 0) return 'Cochez au moins une activité.';
    if (checked.length === ACTIVITIES.length) return 'Une seule fermeture pour tout le centre.';
    return checked.length === 1
      ? `Une fermeture pour l’${checked[0]} uniquement.`
      : `Une fermeture par activité cochée (${checked.join(', ')}).`;
  });

  /** Début : dans l'année choisie, pas dans le passé. Fin : au plus le 31 janvier suivant. */
  protected readonly calendarMin = computed(() =>
    this.year() === this.currentYear ? todayKey() : `${this.year()}-01-01`,
  );
  protected readonly calendarStartMax = computed(() => `${this.year()}-12-31`);
  protected readonly calendarMax = computed(() => `${this.year() + 1}-01-31`);
  /**
   * Fermetures qui empêchent la sélection en cours :
   * toutes pour tout le centre, sinon celles de tout le centre et des activités choisies.
   */
  protected readonly blocked = computed<BlockedRange[]>(() => {
    const editingId = this.editingId();
    const scope = this.scope();
    return this.closures().filter(
      (c) =>
        c.id !== editingId && (scope === null || c.activityType === null || scope.includes(c.activityType)),
    );
  });

  /** Une carte par motif, triée par date de début ; dans chaque carte, une ligne par période. */
  protected readonly groups = computed<ClosureGroup[]>(() => {
    const groups = new Map<string, ClosureGroup>();
    for (const item of mergeClosures(this.visibleClosures())) {
      const key = normalizeReason(item.reason);
      const group = groups.get(key) ?? {
        key,
        reason: item.reason.trim(),
        startDate: item.startDate,
        endDate: item.endDate,
        rows: [],
      };
      if (item.startDate < group.startDate) group.startDate = item.startDate;
      if (item.endDate > group.endDate) group.endDate = item.endDate;
      group.rows.push(item);
      groups.set(key, group);
    }
    return [...groups.values()].sort((a, b) => a.startDate.localeCompare(b.startDate));
  });

  constructor() {
    effect(() => {
      const years = this.visibleYears();
      untracked(() => void this.ensureLoaded(years));
    });
  }

  protected setView(view: CalendarView): void {
    this.view.set(view);
    this.selectedDay.set(null);
  }

  protected navigate(delta: number): void {
    const months = { month: 1, quarter: 3, year: 12 }[this.view()];
    const start = this.periodStart();
    this.anchor.set(new Date(start.getFullYear(), start.getMonth() + delta * months, 1));
    this.selectedDay.set(null);
  }

  protected goToday(): void {
    this.anchor.set(firstOfMonth(new Date()));
    this.selectedDay.set(null);
  }

  protected openMonth(month: Date): void {
    this.anchor.set(firstOfMonth(month));
    this.setView('month');
  }

  protected showMenu(selection: ClosureSelection): void {
    const rect = selection.trigger.getBoundingClientRect();
    this.openMenu.set({
      closures: [...selection.closures].sort(byActivity),
      trigger: selection.trigger,
      top: rect.bottom + 4,
      left: Math.max(8, Math.min(rect.left, window.innerWidth - MENU_WIDTH - 8)),
    });
  }

  /** Une ligne de liste ouvre le même menu que le calendrier. */
  protected showItemMenu(event: Event, item: MergedClosure): void {
    event.stopPropagation();
    this.showMenu({ closures: item.closures, trigger: event.currentTarget as HTMLElement });
  }

  /**
   * Mobile : affiche les fermetures du jour. Desktop : un jour fermé ouvre le menu de ses fermetures,
   * un jour vide et non passé ouvre la création.
   */
  protected onDayClick({ key, closures, trigger }: DayClick): void {
    this.closeMenu();
    if (window.matchMedia(MOBILE_QUERY).matches) {
      this.selectedDay.set(this.selectedDay() === key ? null : key);
    } else if (closures.length > 0) {
      this.showMenu({ closures, trigger });
    } else if (key >= todayKey()) {
      this.createFrom(key);
    }
  }

  protected createFrom(day: string): void {
    this.openForm(null, day, null, '', ACTIVITIES, null);
  }

  protected activityLabel(target: ClosureTarget): string {
    return themeOf(target).label;
  }

  protected dayLabel(key: string): string {
    return formatDate(parseDate(key), 'EEEE d MMMM y', this.locale);
  }

  protected itemLabel(item: MergedClosure): string {
    return closureLabel(item.closures, this.locale);
  }

  protected shortRange(start: string, end: string): string {
    return shortRange(start, end, this.locale);
  }

  protected run({ action, closure }: ClosureActionEvent): void {
    this.closeMenu();
    if (action === 'edit') this.edit(closure);
    else if (action === 'duplicate') this.duplicate(closure);
    else void this.remove(closure);
  }

  /** Ferme le menu ; avec Échap, rend le focus à l'élément qui l'avait ouvert. */
  protected closeMenu(restoreFocus = false): void {
    const trigger = this.openMenu()?.trigger;
    this.openMenu.set(null);
    if (restoreFocus) trigger?.focus();
  }

  /** Fermeture existante que les dates choisies chevauchent, pour les activités choisies. */
  protected conflict(): BlockedRange | undefined {
    const { start, end } = this.range;
    if (!start || !end) return undefined;
    return this.blocked().find((b) => b.startDate <= end && b.endDate >= start);
  }

  protected toggleActivity(activity: Activity, checked: boolean): void {
    this.formActivities.update((current) =>
      ACTIVITIES.filter((a) => (a === activity ? checked : current.includes(a))),
    );
  }

  /** Le calendrier du formulaire s'ouvre sur la période regardée, sans date présélectionnée. */
  protected create(): void {
    this.openForm(null, null, null, '', ACTIVITIES, null, this.creationMonth());
  }

  /**
   * Mois : ce mois. Trimestre : le mois courant s'il en fait partie, sinon le premier. Année : le mois courant
   * pour l'année en cours, sinon janvier. Un mois entièrement passé est remplacé par le mois courant.
   */
  private creationMonth(): string {
    const current = firstOfMonth(new Date());
    const start = this.periodStart();
    const containsCurrent = start <= current && current <= this.periodEnd();
    const month = this.view() !== 'month' && containsCurrent ? current : start;
    const monthEnd = new Date(month.getFullYear(), month.getMonth() + 1, 0);
    return dateKey(dateKey(monthEnd) < todayKey() ? current : month);
  }

  protected edit(closure: Closure): void {
    this.openForm(closure.id, closure.startDate, closure.endDate, closure.reason, ACTIVITIES, closure.activityType);
  }

  /** Formulaire de création pré-rempli avec les dates, le motif et l'activité de la fermeture. */
  protected duplicate(closure: Closure): void {
    this.openForm(
      null,
      closure.startDate,
      closure.endDate,
      closure.reason,
      closure.activityType ? [closure.activityType] : ACTIVITIES,
      null,
    );
  }

  protected closeForm(): void {
    this.formDialog().nativeElement.close();
  }

  protected async save(): Promise<void> {
    const { start, end } = this.range;
    const id = this.editingId();
    if (this.pending() || !start || !end || (id === null && this.formActivities().length === 0)) return;
    const scope = this.scope();
    const reason = this.reason.trim();

    this.pending.set(true);
    this.formError.set('');
    try {
      const impact = await firstValueFrom(this.closureApi.impact(start, end, scope ?? []));
      if (
        impact.sessions > 0 &&
        !(await this.ui.confirmer(
          `${impact.sessions} séance(s) seront annulées et ${impact.clients} inscrit(s) notifié(s) et remboursé(s). Continuer ?`,
          true,
        ))
      ) {
        return;
      }

      const result = await firstValueFrom(
        id === null
          ? this.closureApi.create({ startDate: start, endDate: end, reason, activityTypes: scope ?? [] })
          : this.closureApi.update(id, {
              startDate: start,
              endDate: end,
              reason,
              activityType: this.formActivity(),
            }),
      );
      this.closeForm();
      this.ui.afficher(this.savedMessage(result, id === null));
      await this.reload();
    } catch (error) {
      const message = this.errorMessage(error as HttpErrorResponse);
      this.formError.set(message);
      this.ui.afficher(message, true);
    } finally {
      this.pending.set(false);
    }
  }

  protected async remove(closure: Closure): Promise<void> {
    if (this.pending()) return;
    const scope = closure.activityType ?? 'de tout le centre';
    if (
      !(await this.ui.confirmer(
        `Supprimer la fermeture ${scope} « ${closure.reason} » ? Les séances déjà annulées ne seront pas rétablies.`,
        true,
      ))
    ) {
      return;
    }

    this.pending.set(true);
    try {
      await firstValueFrom(this.closureApi.delete(closure.id));
      this.ui.afficher('Fermeture supprimée.');
      await this.reload();
    } catch (error) {
      this.ui.afficher(this.errorMessage(error as HttpErrorResponse), true);
    } finally {
      this.pending.set(false);
    }
  }

  private savedMessage(result: SaveClosureResponse, created: boolean): string {
    let message: string;
    if (!created) {
      message = 'Fermeture modifiée.';
    } else if (result.closures.length === 1 && result.closures[0].activityType === null) {
      message = 'Fermeture créée pour tout le centre.';
    } else {
      const names = result.closures.map((c) => c.activityType).join(', ');
      message =
        result.closures.length === 1
          ? `1 fermeture créée (${names}).`
          : `${result.closures.length} fermetures créées (${names}).`;
    }
    return result.cancelledSessions > 0
      ? `${message} ${result.cancelledSessions} séance(s) annulée(s), ${result.notifiedClients} inscrit(s) notifié(s).`
      : message;
  }

  /**
   * Le mini-calendrier s'ouvre sur le mois de la date pré-remplie, sinon sur initialMonth ; son année n'est
   * jamais antérieure à l'année en cours.
   */
  private openForm(
    id: number | null,
    start: string | null,
    end: string | null,
    reason: string,
    activities: Activity[],
    activity: Activity | null,
    initialMonth: string | null = null,
  ): void {
    const shown = start ?? initialMonth;
    const year = Math.max(shown ? Number(shown.slice(0, 4)) : this.currentYear, this.currentYear);
    this.year.set(year);
    this.formMonth.set(initialMonth);
    void this.ensureLoaded([year, year + 1]);
    this.editingId.set(id);
    this.formActivities.set(activities);
    this.formActivity.set(activity);
    this.range = { start, end };
    this.reason = reason;
    this.formError.set('');
    this.formOpen.set(true);
    this.formDialog().nativeElement.showModal();
  }

  private async ensureLoaded(years: number[]): Promise<void> {
    const missing = years.filter((year) => !this.loadedYears.has(year));
    if (missing.length === 0) {
      this.loading.set(false);
      return;
    }
    try {
      const results = await Promise.all(missing.map((year) => firstValueFrom(this.closureApi.getByYear(year))));
      missing.forEach((year, i) => this.loadedYears.set(year, results[i]));
      this.publish();
    } catch (error) {
      this.ui.afficher(this.errorMessage(error as HttpErrorResponse), true);
    } finally {
      this.loading.set(false);
    }
  }

  private async reload(): Promise<void> {
    const years = [...new Set([...this.loadedYears.keys(), ...this.visibleYears()])];
    this.loadedYears.clear();
    await this.ensureLoaded(years);
  }

  /** Une fermeture à cheval sur deux années est renvoyée pour chacune : on ne la garde qu'une fois. */
  private publish(): void {
    const byId = new Map<number, Closure>();
    for (const closures of this.loadedYears.values()) {
      for (const closure of closures) byId.set(closure.id, closure);
    }
    this.closures.set([...byId.values()]);
  }

  private errorMessage(error: HttpErrorResponse): string {
    const validationMessages = Object.values(error.error?.errors ?? {}).flat();
    return (
      error.error?.error ??
      validationMessages[0] ??
      'L’opération a échoué. Réessayez dans un instant.'
    );
  }
}
