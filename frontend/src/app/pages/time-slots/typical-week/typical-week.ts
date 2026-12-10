import { Component, computed, input, output, signal } from '@angular/core';
import { SESSION_DURATION_MINUTES } from '../../../core/planning-api.service';
import { Activity } from '../../../core/schedule-api.service';
import { DayOfWeek, TimeSlot } from '../../../core/time-slot-api.service';
import { ClosureIcon } from '../../../shared/closures/closure-icon';
import { themeOf } from '../../../shared/closures/closure-theme';

/** Empty spot clicked in a day column. hour uses "HH:mm", rounded to the quarter hour. */
export interface TypicalWeekSpot {
  day: DayOfWeek;
  hour: string;
}

interface PlacedSlot {
  slot: TimeSlot;
  top: number;
  time: string;
  own: boolean;
  label: string;
}

interface Column {
  value: DayOfWeek;
  label: string;
  short: string;
  slots: PlacedSlot[];
}

const DAYS: { value: DayOfWeek; label: string; short: string }[] = [
  { value: 'Monday', label: 'Lundi', short: 'Lun.' },
  { value: 'Tuesday', label: 'Mardi', short: 'Mar.' },
  { value: 'Wednesday', label: 'Mercredi', short: 'Mer.' },
  { value: 'Thursday', label: 'Jeudi', short: 'Jeu.' },
  { value: 'Friday', label: 'Vendredi', short: 'Ven.' },
  { value: 'Saturday', label: 'Samedi', short: 'Sam.' },
  { value: 'Sunday', label: 'Dimanche', short: 'Dim.' },
];

const MINUTE_PX = 0.8;
const DEFAULT_START = 8 * 60;
const DEFAULT_END = 22 * 60;
const MENU_WIDTH = 176;

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function clock(minutes: number): string {
  return `${pad(Math.floor(minutes / 60))}:${pad(minutes % 60)}`;
}

function minutesOf(time: string): number {
  const [hours, minutes] = time.split(':').map(Number);
  return hours * 60 + minutes;
}

/**
 * Typical week from Monday to Sunday. Slots of the selected activity are actionable blocks,
 * other activities appear in light grey to show the pool is taken. On mobile, one day is shown at a time.
 */
@Component({
  selector: 'app-typical-week',
  imports: [ClosureIcon],
  templateUrl: './typical-week.html',
  styleUrl: './typical-week.css',
  host: {
    '(document:click)': 'closeMenu()',
    '(document:keydown.escape)': 'closeMenu(true)',
    '(window:resize)': 'closeMenu()',
    '(window:scroll)': 'closeMenu()',
  },
})
export class TypicalWeek {
  /** Slots of every activity. */
  readonly slots = input.required<TimeSlot[]>();
  readonly activity = input.required<Activity>();
  readonly disabled = input(false);

  readonly edit = output<TimeSlot>();
  readonly remove = output<TimeSlot>();
  readonly add = output<TypicalWeekSpot>();

  protected readonly minutePx = MINUTE_PX;
  protected readonly blockHeight = SESSION_DURATION_MINUTES * MINUTE_PX;
  protected readonly mobileDay = signal((new Date().getDay() + 6) % 7);
  protected readonly menu = signal<{ slot: TimeSlot; top: number; left: number } | null>(null);
  private menuAnchor: HTMLElement | null = null;

  protected readonly color = computed(() => themeOf(this.activity()).color);

  protected readonly range = computed(() => {
    const starts = this.slots().map((s) => minutesOf(s.startTime));
    const first = Math.min(DEFAULT_START, ...starts);
    const last = Math.max(DEFAULT_END, ...starts.map((m) => m + SESSION_DURATION_MINUTES));
    const start = Math.floor(first / 60) * 60;
    const end = Math.min(24 * 60, Math.ceil(last / 60) * 60);
    return { start, end, height: (end - start) * MINUTE_PX };
  });

  protected readonly hours = computed(() => {
    const { start, end } = this.range();
    return Array.from({ length: (end - start) / 60 }, (_, i) => ({
      text: clock(start + i * 60),
      top: i * 60 * MINUTE_PX,
    }));
  });

  protected readonly columns = computed<Column[]>(() => {
    const { start } = this.range();
    return DAYS.map((day) => ({
      ...day,
      slots: this.slots()
        .filter((s) => s.dayOfWeek === day.value)
        .map((slot) => {
          const minutes = minutesOf(slot.startTime);
          const time = clock(minutes);
          const own = slot.activityType === this.activity();
          return {
            slot,
            top: (minutes - start) * MINUTE_PX,
            time,
            own,
            label: own ? `${day.label} ${time}, ${slot.activityType}` : `Bassin occupé : ${slot.activityType} ${time}`,
          };
        })
        .sort((a, b) => a.top - b.top),
    }));
  });

  protected readonly mobileLabel = computed(() => DAYS[this.mobileDay()].label);

  protected moveDay(step: number): void {
    this.mobileDay.update((i) => Math.min(6, Math.max(0, i + step)));
  }

  protected openMenu(slot: TimeSlot, event: MouseEvent): void {
    event.stopPropagation();
    if (this.disabled()) return;
    const anchor = event.currentTarget as HTMLElement;
    const rect = anchor.getBoundingClientRect();
    this.menuAnchor = anchor;
    this.menu.set({
      slot,
      top: rect.bottom + 4,
      left: Math.max(8, Math.min(rect.left, window.innerWidth - MENU_WIDTH - 8)),
    });
    setTimeout(() => document.querySelector<HTMLElement>('.menu-creneau button')?.focus());
  }

  /** Closes the menu. Escape also restores focus to the block that opened it. */
  protected closeMenu(restoreFocus = false): void {
    if (!this.menu()) return;
    this.menu.set(null);
    if (restoreFocus) this.menuAnchor?.focus();
    this.menuAnchor = null;
  }

  protected choose(action: 'edit' | 'remove', slot: TimeSlot): void {
    this.closeMenu();
    if (action === 'edit') this.edit.emit(slot);
    else this.remove.emit(slot);
  }

  protected addAt(day: DayOfWeek, event: MouseEvent): void {
    if (this.disabled()) return;
    const column = event.currentTarget as HTMLElement;
    const offset = event.clientY - column.getBoundingClientRect().top;
    const { start, end } = this.range();
    const minutes = Math.round((start + offset / MINUTE_PX) / 15) * 15;
    const hour = Math.min(Math.max(start, minutes), Math.min(end, 24 * 60 - 15));
    this.add.emit({ day, hour: clock(hour) });
  }

  protected addFromKeyboard(day: DayOfWeek): void {
    if (this.disabled()) return;
    this.add.emit({ day, hour: '18:30' });
  }

  protected stop(event: Event): void {
    event.stopPropagation();
  }
}
