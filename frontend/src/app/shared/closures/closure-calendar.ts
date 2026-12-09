import { formatDate } from '@angular/common';
import { Closure } from '../../core/closure-api.service';
import { Activity } from '../../core/schedule-api.service';
import { themeOf } from './closure-theme';

export const ACTIVITIES: Activity[] = ['Aquabike', 'Aquagym', 'Aquapower'];

/** Width below which the calendar switches to its mobile layout. */
export const MOBILE_QUERY = '(max-width: 600px)';

/** Closure calendar view. */
export type CalendarView = 'month' | 'quarter' | 'year';

/** Closures selected in the calendar and the clicked element used to anchor the menu. */
export interface ClosureSelection {
  closures: Closure[];
  trigger: HTMLElement;
}

/** Closures with the same reason and dates are displayed as a single chip. */
export interface MergedClosure {
  key: string;
  reason: string;
  startDate: string;
  endDate: string;
  closures: Closure[];
}

function pad(value: number): string {
  return String(value).padStart(2, '0');
}

export function dateKey(date: Date): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

export function parseDate(key: string): Date {
  return new Date(`${key}T00:00`);
}

export function addDays(date: Date, days: number): Date {
  const result = new Date(date);
  result.setDate(result.getDate() + days);
  return result;
}

export function todayKey(): string {
  return dateKey(new Date());
}

/** Monday of the week containing the date. */
export function startOfWeek(date: Date): Date {
  return addDays(new Date(date.getFullYear(), date.getMonth(), date.getDate()), -((date.getDay() + 6) % 7));
}

export function isPast(closure: { endDate: string }): boolean {
  return closure.endDate < todayKey();
}

/** Sorts centre-wide closures first, then by activity. */
export function byActivity(a: Closure, b: Closure): number {
  return (a.activityType ?? '').localeCompare(b.activityType ?? '');
}

/** Groups closures by matching reason and dates and sorts them by start date. */
export function mergeClosures(closures: Closure[]): MergedClosure[] {
  const groups = new Map<string, MergedClosure>();
  for (const closure of [...closures].sort(byActivity)) {
    const key = `${closure.reason}|${closure.startDate}|${closure.endDate}`;
    const group = groups.get(key) ?? {
      key,
      reason: closure.reason,
      startDate: closure.startDate,
      endDate: closure.endDate,
      closures: [],
    };
    group.closures.push(closure);
    groups.set(key, group);
  }
  return [...groups.values()].sort(
    (a, b) => a.startDate.localeCompare(b.startDate) || b.endDate.localeCompare(a.endDate),
  );
}

/** Full labels include dates such as "25 December 2026" and ranges such as "28 December 2026 to 3 January 2027". */
export function longRange(start: string, end: string, locale: string): string {
  const format = (key: string, pattern: string) => formatDate(parseDate(key), pattern, locale);
  if (start === end) return `le ${format(start, 'd MMMM y')}`;
  if (start.slice(0, 4) !== end.slice(0, 4)) return `du ${format(start, 'd MMMM y')} au ${format(end, 'd MMMM y')}`;
  return start.slice(0, 7) === end.slice(0, 7)
    ? `du ${format(start, 'd')} au ${format(end, 'd MMMM y')}`
    : `du ${format(start, 'd MMMM')} au ${format(end, 'd MMMM y')}`;
}

/** Short labels include dates such as "25 December" and ranges such as "28 May to 3 June". Include years only when the range crosses into another year. */
export function tooltipRange(start: string, end: string, locale: string): string {
  const format = (key: string, pattern: string) => formatDate(parseDate(key), pattern, locale);
  if (start.slice(0, 4) !== end.slice(0, 4)) return longRange(start, end, locale);
  if (start === end) return `le ${format(start, 'd MMMM')}`;
  return start.slice(0, 7) === end.slice(0, 7)
    ? `du ${format(start, 'd')} au ${format(end, 'd MMMM')}`
    : `du ${format(start, 'd MMMM')} au ${format(end, 'd MMMM')}`;
}

/** Compact labels include "2 June", "2 → 9 June", and "28 May → 3 June". Include years when the range crosses into another year. */
export function shortRange(start: string, end: string, locale: string): string {
  const format = (key: string, pattern: string) => formatDate(parseDate(key), pattern, locale);
  if (start === end) return format(start, 'd MMMM');
  if (start.slice(0, 4) !== end.slice(0, 4)) return `${format(start, 'd MMM y')} → ${format(end, 'd MMM y')}`;
  return start.slice(0, 7) === end.slice(0, 7)
    ? `${format(start, 'd')} → ${format(end, 'd MMMM')}`
    : `${format(start, 'd MMMM')} → ${format(end, 'd MMMM')}`;
}

/** Labels a closure group's targets with the entire centre or a list of activity names. */
export function targetsLabel(closures: Closure[]): string {
  return closures.map((c) => themeOf(c.activityType).label).join(', ');
}

/**
 * The tooltip includes the reason, affected activities, and short date range.
 * Closures with matching reasons and dates are grouped, and semicolons separate distinct groups.
 */
export function closureTooltip(closures: Closure[], locale: string): string {
  return mergeClosures(closures)
    .map((m) => `${m.reason} — ${targetsLabel(m.closures)}, ${tooltipRange(m.startDate, m.endDate, locale)}`)
    .join(' ; ');
}

/** Full accessible label with the closure reason, affected activities, and date range including the year. */
export function closureLabel(closures: Closure[], locale: string): string {
  const first = closures[0];
  return `${first.reason}, ${targetsLabel(closures)}, ${longRange(first.startDate, first.endDate, locale)}`;
}
