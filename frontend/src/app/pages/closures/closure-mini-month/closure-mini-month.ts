import { formatDate } from '@angular/common';
import { Component, computed, inject, input, LOCALE_ID, output } from '@angular/core';
import { Closure } from '../../../core/closure-api.service';
import { Activity } from '../../../core/schedule-api.service';
import {
  ACTIVITIES,
  byActivity,
  ClosureSelection,
  closureTooltip,
  dateKey,
  todayKey,
} from '../../../shared/closures/closure-calendar';
import { ClosureIcon } from '../../../shared/closures/closure-icon';
import { DayClosureMark, DayMark } from '../../../shared/closures/day-mark';

interface MiniDay {
  key: string;
  day: number;
  past: boolean;
  today: boolean;
  closures: Closure[];
  mark: DayClosureMark;
  /** Closed activities on a day when the centre remains open. */
  activities: Activity[];
  tooltip: string;
  label: string;
}

/**
 * A mini calendar. The small year view uses a filled dot for a centre-wide closure and a ring for activity closures.
 * The larger quarter view uses a filled dot for a centre-wide closure and activity icons below the day number.
 */
@Component({
  selector: 'app-closure-mini-month',
  imports: [ClosureIcon, DayMark],
  templateUrl: './closure-mini-month.html',
  styleUrl: './closure-mini-month.css',
  host: { '[class.grand]': 'large()' },
})
export class ClosureMiniMonth {
  private readonly locale = inject(LOCALE_ID);

  /** First day of the displayed month. */
  readonly month = input.required<Date>();
  readonly closures = input<Closure[]>([]);
  /** Enlarged rendering for the quarter view, with activity icons. */
  readonly large = input(false);

  readonly closureSelect = output<ClosureSelection>();
  readonly monthClick = output<Date>();

  protected readonly initials = ['L', 'M', 'M', 'J', 'V', 'S', 'D'];

  protected readonly title = computed(() => formatDate(this.month(), 'MMMM', this.locale));
  protected readonly longTitle = computed(() => formatDate(this.month(), 'MMMM y', this.locale));
  protected readonly blanks = computed(() =>
    Array.from({ length: (this.month().getDay() + 6) % 7 }, (_, i) => i),
  );

  protected readonly days = computed<MiniDay[]>(() => {
    const first = this.month();
    const length = new Date(first.getFullYear(), first.getMonth() + 1, 0).getDate();
    const monthStart = dateKey(first);
    const monthEnd = dateKey(new Date(first.getFullYear(), first.getMonth(), length));
    const inMonth = this.closures().filter((c) => c.startDate <= monthEnd && c.endDate >= monthStart);
    const today = todayKey();
    return Array.from({ length }, (_, i) =>
      this.day(new Date(first.getFullYear(), first.getMonth(), i + 1), inMonth, today),
    );
  });

  protected select(event: Event, day: MiniDay): void {
    event.stopPropagation();
    this.closureSelect.emit({ closures: day.closures, trigger: event.currentTarget as HTMLElement });
  }

  private day(date: Date, closures: Closure[], today: string): MiniDay {
    const key = dateKey(date);
    const closed = closures.filter((c) => c.startDate <= key && key <= c.endDate).sort(byActivity);
    const wholeCentre = closed.some((c) => c.activityType === null);
    const activities = wholeCentre ? [] : ACTIVITIES.filter((a) => closed.some((c) => c.activityType === a));
    const tooltip = closureTooltip(closed, this.locale);
    const label = formatDate(date, 'EEEE d MMMM y', this.locale);
    return {
      key,
      day: date.getDate(),
      past: key < today,
      today: key === today,
      closures: closed,
      mark: wholeCentre ? 'centre' : activities.length > 0 && !this.large() ? 'activities' : 'none',
      activities: this.large() ? activities : [],
      tooltip,
      label: tooltip ? `${label} : ${tooltip}` : label,
    };
  }
}
