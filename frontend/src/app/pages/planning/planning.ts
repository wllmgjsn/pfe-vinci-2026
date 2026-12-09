import { DatePipe, formatDate } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  ElementRef,
  inject,
  LOCALE_ID,
  signal,
  viewChild,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import {
  MAX_PLANNING_WEEKS,
  PlannedSession,
  PlanningApi,
  PlanningClosure,
  SESSION_DURATION_MINUTES,
} from '../../core/planning-api.service';
import { Activity } from '../../core/schedule-api.service';
import { Ui } from '../../core/ui.service';
import { WeekGrid, WeekGridClosure } from '../../shared/week-grid/week-grid';

/** Séance du brouillon, identifiée localement par key. */
interface DraftSession extends PlannedSession {
  key: number;
}

interface Period {
  from: string;
  to: string;
  weeks: number;
  closures: PlanningClosure[];
}

const EARLIEST_START = 8 * 60;
const LATEST_START = 21 * 60 + 30;
const DAY_MS = 24 * 60 * 60_000;

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function dateKey(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

function parseDate(key: string): Date {
  return new Date(`${key}T00:00`);
}

function addDays(date: Date, days: number): Date {
  const result = new Date(date);
  result.setDate(result.getDate() + days);
  return result;
}

function startOfWeek(date: Date): Date {
  const monday = new Date(date.getFullYear(), date.getMonth(), date.getDate());
  monday.setDate(monday.getDate() - ((monday.getDay() + 6) % 7));
  return monday;
}

function minutesOfDay(date: Date): number {
  return date.getHours() * 60 + date.getMinutes();
}

/** UC13 : générer le planning à partir de la semaine type. Rien n'est enregistré avant la confirmation. */
@Component({
  selector: 'app-planning',
  imports: [DatePipe, FormsModule, WeekGrid],
  templateUrl: './planning.html',
  styleUrl: './planning.css',
  host: { '(window:beforeunload)': 'warnIfDraft($event)' },
})
export class Planning {
  private readonly planningApi = inject(PlanningApi);
  private readonly router = inject(Router);
  private readonly ui = inject(Ui);
  private readonly locale = inject(LOCALE_ID);
  private readonly sessionDialog = viewChild.required<ElementRef<HTMLDialogElement>>('sessionDialog');
  private readonly confirmDialog = viewChild.required<ElementRef<HTMLDialogElement>>('confirmDialog');
  private nextKey = 0;

  protected readonly activities: Activity[] = ['Aquabike', 'Aquagym', 'Aquapower'];
  protected readonly maxWeeks = MAX_PLANNING_WEEKS;

  protected weekCount = 4;
  protected readonly period = signal<Period | null>(null);
  protected readonly draft = signal<DraftSession[]>([]);
  protected readonly weekIndex = signal(0);
  protected readonly pending = signal(false);
  protected readonly error = signal('');

  protected readonly editing = signal<DraftSession | null>(null);
  protected readonly adding = signal(false);
  protected readonly formError = signal('');
  protected formActivity: Activity = 'Aquabike';
  protected formDate = '';
  protected formTime = '18:30';
  protected formPlaces = 16;

  protected readonly weekStarts = computed<Date[]>(() => {
    const period = this.period();
    if (!period) return [];
    const last = startOfWeek(parseDate(period.to));
    const starts: Date[] = [];
    for (let week = startOfWeek(parseDate(period.from)); week <= last; week = addDays(week, 7)) {
      starts.push(week);
    }
    return starts;
  });

  /** Fermetures de la période, plus les jours hors période affichés comme fermés. */
  protected readonly gridClosures = computed<WeekGridClosure[]>(() => {
    const period = this.period();
    if (!period) return [];
    return [
      ...period.closures,
      {
        startDate: '0000-01-01',
        endDate: dateKey(addDays(parseDate(period.from), -1)),
        reason: null,
        outOfPeriod: true,
      },
      {
        startDate: dateKey(addDays(parseDate(period.to), 1)),
        endDate: '9999-12-31',
        reason: null,
        outOfPeriod: true,
      },
    ];
  });

  protected async generate(): Promise<void> {
    if (this.pending()) return;
    this.pending.set(true);
    this.error.set('');
    try {
      const weeks = this.weekCount;
      const proposal = await firstValueFrom(this.planningApi.propose(weeks));
      this.period.set({ from: proposal.from, to: proposal.to, weeks, closures: proposal.closures });
      this.draft.set(proposal.sessions.map((s) => ({ ...s, key: this.nextKey++ })));
      this.weekIndex.set(0);
    } catch (error) {
      this.error.set(this.errorMessage(error as HttpErrorResponse));
    } finally {
      this.pending.set(false);
    }
  }

  /** Retour à l'étape 1, nombre de semaines conservé. Demande confirmation s'il y a un brouillon. */
  protected async restart(): Promise<void> {
    if (
      this.draft().length > 0 &&
      !(await this.ui.confirmer(
        'Attention : les modifications du planning en cours seront perdues. Continuer ?',
        true,
      ))
    ) {
      return;
    }
    const period = this.period();
    if (period) this.weekCount = period.weeks;
    this.period.set(null);
    this.draft.set([]);
    this.error.set('');
  }

  protected changeWeek(delta: number): void {
    this.weekIndex.update((i) => Math.min(Math.max(i + delta, 0), this.weekStarts().length - 1));
  }

  protected openAdd(): void {
    const period = this.period();
    const weekStart = this.weekStarts()[this.weekIndex()];
    if (!period || !weekStart) return;
    const firstOpenDay = Array.from({ length: 7 }, (_, i) => dateKey(addDays(weekStart, i))).find(
      (key) => key >= period.from && key <= period.to && !this.closureOn(key, 'Aquabike'),
    );
    this.editing.set(null);
    this.adding.set(true);
    this.formActivity = 'Aquabike';
    this.formDate = firstOpenDay ?? period.from;
    this.formTime = '18:30';
    this.formPlaces = 16;
    this.formError.set('');
    this.sessionDialog().nativeElement.showModal();
  }

  protected openEdit(session: DraftSession): void {
    const date = new Date(session.startsAt);
    this.editing.set(session);
    this.adding.set(false);
    this.formActivity = session.activityType;
    this.formDate = dateKey(date);
    this.formTime = `${pad(date.getHours())}:${pad(date.getMinutes())}`;
    this.formPlaces = session.maxParticipants;
    this.formError.set('');
    this.sessionDialog().nativeElement.showModal();
  }

  protected closeSessionDialog(): void {
    this.sessionDialog().nativeElement.close();
  }

  protected onSessionDialogClose(): void {
    this.editing.set(null);
    this.adding.set(false);
  }

  protected saveSession(): void {
    const period = this.period();
    if (!period) return;
    const editing = this.editing();

    const startsAt = new Date(`${this.formDate}T${this.formTime}`);
    const error = this.validate(startsAt, editing?.key ?? null, period);
    if (error) {
      this.formError.set(error);
      return;
    }

    if (editing) {
      this.draft.update((sessions) =>
        sessions.map((s) =>
          s.key === editing.key
            ? { ...s, startsAt: startsAt.toISOString(), maxParticipants: this.formPlaces }
            : s,
        ),
      );
    } else {
      this.draft.update((sessions) => [
        ...sessions,
        {
          key: this.nextKey++,
          activityType: this.formActivity,
          startsAt: startsAt.toISOString(),
          maxParticipants: this.formPlaces,
          timeSlotId: null,
        },
      ]);
    }

    this.showWeekOf(startsAt);
    this.closeSessionDialog();
  }

  protected removeSession(): void {
    const editing = this.editing();
    if (!editing) return;
    this.draft.update((sessions) => sessions.filter((s) => s.key !== editing.key));
    this.closeSessionDialog();
  }

  protected askConfirm(): void {
    this.confirmDialog().nativeElement.showModal();
  }

  protected closeConfirm(): void {
    this.confirmDialog().nativeElement.close();
  }

  protected async confirmSave(): Promise<void> {
    const period = this.period();
    if (!period || this.pending()) return;
    this.pending.set(true);
    this.error.set('');
    try {
      const sessions = this.draft().map(({ activityType, startsAt, maxParticipants, timeSlotId }) => ({
        activityType,
        startsAt,
        maxParticipants,
        timeSlotId,
      }));
      const { created } = await firstValueFrom(
        this.planningApi.save(period.from, period.to, sessions),
      );
      this.draft.set([]);
      this.period.set(null);
      this.closeConfirm();
      this.ui.afficher(`${created} séances enregistrées.`);
      await this.router.navigateByUrl('/horaires');
    } catch (error) {
      this.closeConfirm();
      this.error.set(this.errorMessage(error as HttpErrorResponse));
    } finally {
      this.pending.set(false);
    }
  }

  protected warnIfDraft(event: BeforeUnloadEvent): void {
    if (this.draft().length > 0) {
      event.preventDefault();
    }
  }

  private validate(startsAt: Date, key: number | null, period: Period): string {
    if (Number.isNaN(startsAt.getTime())) {
      return 'Indiquez une date et une heure valides.';
    }
    const minutes = minutesOfDay(startsAt);
    if (minutes < EARLIEST_START || minutes > LATEST_START) {
      return 'L’heure doit être comprise entre 08:00 et 21:30.';
    }
    const day = dateKey(startsAt);
    if (day < period.from || day > period.to) {
      return `Cette date est hors de la période (du ${this.formatDay(period.from)} au ${this.formatDay(period.to)}).`;
    }
    const closure = this.closureOn(day, this.formActivity);
    if (closure) {
      const reason = closure.reason ? ` (${closure.reason})` : '';
      return closure.activityType
        ? `L’${closure.activityType} est fermé ce jour-là${reason}.`
        : `Le centre est fermé ce jour-là${reason}.`;
    }
    if (startsAt.getTime() <= Date.now()) {
      return 'Cette date est déjà passée.';
    }
    if (!Number.isInteger(this.formPlaces) || this.formPlaces < 1) {
      return 'Il faut au moins une place.';
    }
    const clash = this.draft().find(
      (s) =>
        s.key !== key &&
        Math.abs(new Date(s.startsAt).getTime() - startsAt.getTime()) <
          SESSION_DURATION_MINUTES * 60_000,
    );
    if (clash) {
      return `Cette séance chevauche ${clash.activityType} le ${formatDate(clash.startsAt, "EEEE d MMMM 'à' HH:mm", this.locale)}.`;
    }
    return '';
  }

  private closureOn(key: string, activity: Activity): PlanningClosure | null {
    return (
      this.period()?.closures.find(
        (c) =>
          c.startDate <= key && key <= c.endDate && (c.activityType === null || c.activityType === activity),
      ) ?? null
    );
  }

  private showWeekOf(date: Date): void {
    const start = startOfWeek(date).getTime();
    const index = this.weekStarts().findIndex((w) => Math.abs(w.getTime() - start) < DAY_MS / 2);
    if (index >= 0) this.weekIndex.set(index);
  }

  private formatDay(key: string): string {
    return formatDate(parseDate(key), 'd MMMM', this.locale);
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
