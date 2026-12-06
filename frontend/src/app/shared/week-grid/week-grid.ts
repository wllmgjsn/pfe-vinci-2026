import { DatePipe } from '@angular/common';
import { Component, computed, input, output } from '@angular/core';
import { SESSION_DURATION_MINUTES } from '../../core/planning-api.service';
import { Activity } from '../../core/schedule-api.service';

/** Séance affichable dans la grille. startsAt en ISO. */
export interface WeekGridSession {
  activityType: Activity;
  startsAt: string;
  maxParticipants: number;
}

/** Fermeture : dates "yyyy-MM-dd", bornes incluses. */
export interface WeekGridClosure {
  startDate: string;
  endDate: string;
  reason: string | null;
}

interface GridDay {
  date: Date;
  key: string;
  closure: WeekGridClosure | null;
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
 * Grille d'une semaine (lundi → dimanche), compacte : la plage horaire suit les séances affichées
 * et toute plage vide de plus d'une heure est repliée en une bande fine.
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
  /** Lundi de la semaine affichée. */
  readonly week = input.required<Date>();
  readonly sessionClick = output<T>();

  protected readonly halfHourPx = STEP_MINUTES * MINUTE_PX;
  protected readonly blockHeight = SESSION_DURATION_MINUTES * MINUTE_PX;

  protected readonly days = computed<GridDay[]>(() =>
    Array.from({ length: 7 }, (_, i) => {
      const date = new Date(this.week());
      date.setDate(date.getDate() + i);
      const key = dateKey(date);
      return {
        date,
        key,
        closure: this.closures().find((c) => c.startDate <= key && key <= c.endDate) ?? null,
      };
    }),
  );

  protected readonly rows = computed<(VisibleRow<T> | BandRow)[]>(() => {
    const days = this.days();
    const keys = new Set(days.map((d) => d.key));
    const weekSessions = this.sessions()
      .map((session) => ({ session, date: new Date(session.startsAt) }))
      .filter(({ date }) => keys.has(dateKey(date)));

    const ranges = weekSessions
      .map(({ date }) => minutesOfDay(date))
      .sort((a, b) => a - b)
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
            .filter(({ date }) => {
              const minutes = minutesOfDay(date);
              return dateKey(date) === day.key && minutes >= segment.start && minutes < segment.end;
            })
            .map(({ session, date }) => ({
              session,
              top: (minutesOfDay(date) - segment.start) * MINUTE_PX,
              text: `${clock(minutesOfDay(date))} · ${session.activityType} · ${session.maxParticipants} pl.`,
            })),
        })),
      });
    }
    return rows;
  });
}
