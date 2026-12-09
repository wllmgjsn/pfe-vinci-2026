import { DatePipe } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { SESSION_DURATION_MINUTES } from '../../core/planning-api.service';
import { Activity } from '../../core/schedule-api.service';

/** Session displayed in the grid. startsAt uses ISO format. */
export interface WeekGridSession {
  activityType: Activity;
  startsAt: string;
  maxParticipants: number;
}

/**
 * Closure dates use the inclusive "yyyy-MM-dd" format. outOfPeriod marks days outside the displayed period.
 * activityType closes only that activity, leaving the day open for others.
 */
export interface WeekGridClosure {
  startDate: string;
  endDate: string;
  reason: string | null;
  outOfPeriod?: boolean;
  activityType?: Activity | null;
}

interface GridDay {
  date: Date;
  key: string;
  closure: WeekGridClosure | null;
  activityClosures: WeekGridClosure[];
}

interface WeekSession<T> {
  session: T;
  key: string;
  minutes: number;
  time: string;
}

interface ListDay<T> {
  day: GridDay;
  sessions: WeekSession<T>[];
}

interface PlacedSession<T> {
  session: T;
  top: number;
  text: string;
}

interface VisibleRow<T> {
  kind: 'visible';
  start: number;
  end: number;
  height: number;
  labels: { text: string; top: number }[];
  cells: { day: GridDay; sessions: PlacedSession<T>[] }[];
}

interface BandRow {
  kind: 'band';
  start: number;
  end: number;
  text: string;
}

const MINUTE_PX = 0.6;
const PADDING_MINUTES = 30;
const MAX_VISIBLE_GAP_MINUTES = 60;
const STEP_MINUTES = 30;

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

function dateKey(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

function clock(minutes: number): string {
  return `${pad(Math.floor(minutes / 60))}:${pad(minutes % 60)}`;
}

function minutesOfDay(date: Date): number {
  return date.getHours() * 60 + date.getMinutes();
}

/**
 * Compact weekly grid from Monday through Sunday. Displayed sessions determine the visible time range,
 * and gaps longer than one hour collapse into a thin band.
 */
@Component({
  selector: 'app-week-grid',
  imports: [DatePipe],
  templateUrl: './week-grid.html',
  styleUrl: './week-grid.css',
})
export class WeekGrid<T extends WeekGridSession> {
  readonly sessions = input.required<T[]>();
  readonly closures = input<WeekGridClosure[]>([]);
  /** Monday of the displayed week. */
  readonly week = input.required<Date>();
  readonly sessionClick = output<T>();

  protected readonly halfHourPx = STEP_MINUTES * MINUTE_PX;
  protected readonly blockHeight = SESSION_DURATION_MINUTES * MINUTE_PX;

  protected readonly days = computed<GridDay[]>(() =>
    Array.from({ length: 7 }, (_, i) => {
      const date = new Date(this.week());
      date.setDate(date.getDate() + i);
      const key = dateKey(date);
      const closures = this.closures().filter((c) => c.startDate <= key && key <= c.endDate);
      return {
        date,
        key,
        closure: closures.find((c) => !c.activityType) ?? null,
        activityClosures: closures.filter((c) => !!c.activityType),
      };
    }),
  );

  /** Sessions in the displayed week, sorted by time. */
  protected readonly weekSessions = computed<WeekSession<T>[]>(() => {
    const keys = new Set(this.days().map((d) => d.key));
    return this.sessions()
      .map((session) => {
        const date = new Date(session.startsAt);
        const minutes = minutesOfDay(date);
        return { session, key: dateKey(date), minutes, time: clock(minutes) };
      })
      .filter((s) => keys.has(s.key))
      .sort((a, b) => a.minutes - b.minutes);
  });

  /** Mobile view shows days with at least one session, closure days for the centre or an activity, and out-of-period days. */
  protected readonly list = computed<ListDay<T>[]>(() =>
    this.days()
      .map((day) => ({ day, sessions: this.weekSessions().filter((s) => s.key === day.key) }))
      .filter(({ day, sessions }) => day.closure || day.activityClosures.length > 0 || sessions.length > 0),
  );

  protected readonly rows = computed<(VisibleRow<T> | BandRow)[]>(() => {
    const days = this.days();
    const weekSessions = this.weekSessions();

    const ranges = weekSessions
      .map(({ minutes }) => minutes)
      .map((start) => ({
        start: Math.max(0, Math.floor((start - PADDING_MINUTES) / STEP_MINUTES) * STEP_MINUTES),
        end: Math.min(
          24 * 60,
          Math.ceil((start + SESSION_DURATION_MINUTES + PADDING_MINUTES) / STEP_MINUTES) * STEP_MINUTES,
        ),
      }));

    const visible: { start: number; end: number }[] = [];
    for (const range of ranges) {
      const last = visible.at(-1);
      if (last && range.start - last.end <= MAX_VISIBLE_GAP_MINUTES) {
        last.end = Math.max(last.end, range.end);
      } else {
        visible.push({ ...range });
      }
    }

    const rows: (VisibleRow<T> | BandRow)[] = [];
    for (const [i, segment] of visible.entries()) {
      const previous = visible[i - 1];
      if (previous) {
        rows.push({
          kind: 'band',
          start: previous.end,
          end: segment.start,
          text: `⋯ ${clock(previous.end)} – ${clock(segment.start)}`,
        });
      }

      const labels = [];
      for (let m = segment.start; m < segment.end; m += STEP_MINUTES) {
        if (m % 60 === 0 || m === segment.start) {
          labels.push({ text: clock(m), top: (m - segment.start) * MINUTE_PX });
        }
      }

      rows.push({
        kind: 'visible',
        start: segment.start,
        end: segment.end,
        height: (segment.end - segment.start) * MINUTE_PX,
        labels,
        cells: days.map((day) => ({
          day,
          sessions: weekSessions
            .filter(({ key, minutes }) => key === day.key && minutes >= segment.start && minutes < segment.end)
            .map(({ session, minutes, time }) => ({
              session,
              top: (minutes - segment.start) * MINUTE_PX,
              text: `${time} · ${session.activityType} · ${session.maxParticipants} pl.`,
            })),
        })),
      });
    }
    return rows;
  });
}
