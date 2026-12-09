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

/** Jour touché dans la grille, avec la case pour placer un menu. */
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
  /** Fermé pour tout le centre : chiffre en pastille pétrole. */
  wholeCentre: boolean;
  /** Activités fermées sans fermeture de tout le centre : une icône chacune. */
  activities: Activity[];
  /** Motifs du jour, sans doublon. */
  reasons: string;
  /** Jour vide et non passé du mois : un clic ouvre la création. */
  creatable: boolean;
  tooltip: string;
  label: string;
}

interface MonthWeek {
  key: string;
  days: MonthDay[];
}

/**
 * Grand calendrier d'un mois (lundi → dimanche). Un jour fermé pour tout le centre a son chiffre en pastille,
 * un jour fermé pour certaines activités porte leurs icônes ; le motif est écrit en dessous.
 */
@Component({
  selector: 'app-closure-month',
  imports: [ClosureIcon, DayMark],
  templateUrl: './closure-month.html',
  styleUrl: './closure-month.css',
})
export class ClosureMonth {
  private readonly locale = inject(LOCALE_ID);

  /** Premier jour du mois affiché. */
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
