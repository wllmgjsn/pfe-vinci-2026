import { formatDate } from '@angular/common';
import { Component, computed, inject, input, LOCALE_ID, output } from '@angular/core';
import { Closure } from '../../../core/closure-api.service';
import { Activity } from '../../../core/schedule-api.service';
import {
  ACTIVITIES,
  addDays,
  byActivity,
  closureTooltip,
  dateKey,
  startOfWeek,
  todayKey,
} from '../../../shared/closures/closure-calendar';
import { ClosureIcon } from '../../../shared/closures/closure-icon';
import { DayMark } from '../../../shared/closures/day-mark';

/** Date tapped in the grid and the cell used to anchor its menu. */
export interface DayClick {
  key: string;
  closures: Closure[];
  trigger: HTMLElement;
}

interface MonthDay {
  key: string;
  day: number;
  inMonth: boolean;
  past: boolean;
  today: boolean;
  closures: Closure[];
  /** On a centre-wide closure day, the day number appears on a teal dot. */
  wholeCentre: boolean;
  /** One icon per closed activity on a day when the centre remains open. */
  activities: Activity[];
  /** Unique closure reasons for the day. */
  reasons: string;
  /** Clicking an empty day that has yet to pass opens the creation form. */
  creatable: boolean;
  tooltip: string;
  label: string;
}

interface MonthWeek {
  key: string;
  days: MonthDay[];
}

/**
 * Full month calendar from Monday through Sunday. A centre-wide closure places the day number on a filled dot.
 * Activity closures show the corresponding icons, with the reason below.
 */
@Component({
  selector: 'app-closure-month',
  imports: [ClosureIcon, DayMark],
  templateUrl: './closure-month.html',
  styleUrl: './closure-month.css',
})
export class ClosureMonth {
  private readonly locale = inject(LOCALE_ID);

  /** First day of the displayed month. */
  readonly month = input.required<Date>();
  readonly closures = input<Closure[]>([]);

  readonly dayClick = output<DayClick>();

  protected readonly weekdays = ['Lun.', 'Mar.', 'Mer.', 'Jeu.', 'Ven.', 'Sam.', 'Dim.'];

  protected readonly weeks = computed<MonthWeek[]>(() => {
    const first = this.month();
    const last = new Date(first.getFullYear(), first.getMonth() + 1, 0);
    const today = todayKey();
    const weeks: MonthWeek[] = [];
    for (let monday = startOfWeek(first); monday <= last; monday = addDays(monday, 7)) {
      const days = Array.from({ length: 7 }, (_, i) => this.day(addDays(monday, i), first, today));
      weeks.push({ key: days[0].key, days });
    }
    return weeks;
  });

  protected clickDay(event: Event, day: MonthDay): void {
    event.stopPropagation();
    this.dayClick.emit({ key: day.key, closures: day.closures, trigger: event.currentTarget as HTMLElement });
  }

  private day(date: Date, first: Date, today: string): MonthDay {
    const key = dateKey(date);
    const inMonth = date.getMonth() === first.getMonth();
    const closures = this.closures()
      .filter((c) => c.startDate <= key && key <= c.endDate)
      .sort(byActivity);
    const wholeCentre = closures.some((c) => c.activityType === null);
    const past = key < today;
    const creatable = inMonth && !past && closures.length === 0;
    const tooltip = closureTooltip(closures, this.locale);
    const label = formatDate(date, 'EEEE d MMMM y', this.locale);
    return {
      key,
      day: date.getDate(),
      inMonth,
      past,
      today: key === today,
      closures,
      wholeCentre,
      activities: wholeCentre ? [] : ACTIVITIES.filter((a) => closures.some((c) => c.activityType === a)),
      reasons: [...new Set(closures.map((c) => c.reason))].join(' · '),
      creatable,
      tooltip,
      label: tooltip ? `${label} : ${tooltip}` : creatable ? `${label}, ajouter une fermeture` : label,
    };
  }
}
