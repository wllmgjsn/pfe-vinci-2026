import { formatDate } from '@angular/common';
import { Component, computed, inject, input, LOCALE_ID, model, OnInit, signal } from '@angular/core';

/** Période choisie, dates "yyyy-MM-dd". end null tant que la fin n'est pas choisie. */
export interface DateRange {
  start: string | null;
  end: string | null;
}

/** Période déjà prise, affichée hachurée et non cliquable. Dates "yyyy-MM-dd", bornes incluses. */
export interface BlockedRange {
  startDate: string;
  endDate: string;
}

interface CalendarDay {
  key: string;
  day: number;
  disabled: boolean;
  blocked: boolean;
  edge: boolean;
  inRange: boolean;
  today: boolean;
}

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function dateKey(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

function parseDate(key: string): Date {
  return new Date(`${key}T00:00`);
}

function addDays(key: string, days: number): string {
  const date = parseDate(key);
  date.setDate(date.getDate() + days);
  return dateKey(date);
}

/**
 * Calendrier d'un mois (lundi → dimanche) pour choisir une période :
 * 1er clic = début, 2e clic = fin (avant le début, il devient le nouveau début), deux clics sur le même jour = un seul jour.
 */
@Component({
  selector: 'app-range-calendar',
  templateUrl: './range-calendar.html',
  styleUrl: './range-calendar.css',
})
export class RangeCalendar implements OnInit {
  private readonly locale = inject(LOCALE_ID);

  /** Premier jour sélectionnable. */
  readonly min = input.required<string>();
  /** Dernier jour sélectionnable comme fin. */
  readonly max = input.required<string>();
  /** Dernier jour sélectionnable comme début (par défaut : max). */
  readonly startMax = input<string | null>(null);
  readonly blocked = input<BlockedRange[]>([]);
  /** Jour ("yyyy-MM-dd") dont le mois s'affiche à l'ouverture quand aucune date n'est choisie (par défaut : min). */
  readonly initialMonth = input<string | null>(null);
  readonly value = model<DateRange>({ start: null, end: null });

  protected readonly weekdays = ['lu', 'ma', 'me', 'je', 've', 'sa', 'di'];
  protected readonly month = signal(new Date());
  private readonly todayKey = dateKey(new Date());

  protected readonly monthLabel = computed(() => formatDate(this.month(), 'MMMM yyyy', this.locale));
  protected readonly canGoBack = computed(() => this.monthKey(this.month()) > this.min().slice(0, 7));
  protected readonly canGoForward = computed(() => this.monthKey(this.month()) < this.max().slice(0, 7));

  /** Fin la plus tardive possible : avant la prochaine période bloquée après le début, et au plus max. */
  private readonly endLimit = computed(() => {
    const start = this.value().start;
    const nextBlocked = this.blocked()
      .filter((b) => start !== null && b.startDate > start)
      .map((b) => addDays(b.startDate, -1))
      .sort()[0];
    return nextBlocked && nextBlocked < this.max() ? nextBlocked : this.max();
  });

  protected readonly weeks = computed<(CalendarDay | null)[][]>(() => {
    const first = new Date(this.month().getFullYear(), this.month().getMonth(), 1);
    const daysInMonth = new Date(first.getFullYear(), first.getMonth() + 1, 0).getDate();
    const { start, end } = this.value();
    const choosingEnd = start !== null && end === null;
    const startMax = this.startMax() ?? this.max();

    const cells: (CalendarDay | null)[] = Array.from({ length: (first.getDay() + 6) % 7 }, () => null);
    for (let day = 1; day <= daysInMonth; day++) {
      const key = dateKey(new Date(first.getFullYear(), first.getMonth(), day));
      const blocked = this.isBlocked(key);
      const canStart = key <= startMax;
      const canEnd = choosingEnd && key >= start && key <= this.endLimit();
      cells.push({
        key,
        day,
        blocked,
        disabled: blocked || key < this.min() || key > this.max() || !(canStart || canEnd),
        edge: key === start || key === end,
        inRange: start !== null && end !== null && key > start && key < end,
        today: key === this.todayKey,
      });
    }
    while (cells.length % 7 !== 0) cells.push(null);

    return Array.from({ length: cells.length / 7 }, (_, i) => cells.slice(i * 7, i * 7 + 7));
  });

  protected readonly summary = computed(() => {
    const { start, end } = this.value();
    if (!start) return 'Choisissez le premier jour de la fermeture.';
    if (!end) return `Du ${this.format(start, 'd MMM yyyy')}… choisissez le dernier jour.`;
    if (start === end) return `Le ${this.format(start, 'd MMM yyyy')}`;
    return `Du ${this.format(start, 'd MMM')} au ${this.format(end, 'd MMM yyyy')}`;
  });

  ngOnInit(): void {
    this.month.set(this.firstOfMonth(parseDate(this.value().start ?? this.initialMonth() ?? this.min())));
  }

  protected changeMonth(delta: number): void {
    const current = this.month();
    this.month.set(new Date(current.getFullYear(), current.getMonth() + delta, 1));
  }

  protected select(day: CalendarDay): void {
    if (day.disabled) return;
    const { start, end } = this.value();
    if (start === null || end !== null || day.key < start) {
      this.value.set({ start: day.key, end: null });
    } else {
      this.value.set({ start, end: day.key });
    }
  }

  private isBlocked(key: string): boolean {
    return this.blocked().some((b) => b.startDate <= key && key <= b.endDate);
  }

  private monthKey(date: Date): string {
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}`;
  }

  private firstOfMonth(date: Date): Date {
    return new Date(date.getFullYear(), date.getMonth(), 1);
  }

  private format(key: string, pattern: string): string {
    return formatDate(parseDate(key), pattern, this.locale);
  }
}
