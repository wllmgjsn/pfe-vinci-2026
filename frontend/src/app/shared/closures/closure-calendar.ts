import { formatDate } from '@angular/common';
import { Closure } from '../../core/closure-api.service';
import { Activity } from '../../core/schedule-api.service';
import { themeOf } from './closure-theme';

export const ACTIVITIES: Activity[] = ['Aquabike', 'Aquagym', 'Aquapower'];

/** Largeur en dessous de laquelle le calendrier passe en affichage mobile. */
export const MOBILE_QUERY = '(max-width: 600px)';

/** Vue du calendrier des fermetures. */
export type CalendarView = 'month' | 'quarter' | 'year';

/** Fermetures choisies dans le calendrier, avec l'élément cliqué pour placer le menu. */
export interface ClosureSelection {
  closures: Closure[];
  trigger: HTMLElement;
}

/** Fermetures de même motif et mêmes dates, affichées comme une seule étiquette. */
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

/** Lundi de la semaine qui contient la date. */
export function startOfWeek(date: Date): Date {
  return addDays(new Date(date.getFullYear(), date.getMonth(), date.getDate()), -((date.getDay() + 6) % 7));
}

export function isPast(closure: { endDate: string }): boolean {
  return closure.endDate < todayKey();
}

/** Tri d'affichage : tout le centre d'abord, puis par activité. */
export function byActivity(a: Closure, b: Closure): number {
  return (a.activityType ?? '').localeCompare(b.activityType ?? '');
}

/** Réunit les fermetures de même motif et mêmes dates, triées par date de début. */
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

/** « le 25 décembre 2026 », « du 10 au 13 juin 2027 », « du 28 mai au 3 juin 2027 », « du 28 décembre 2026 au 3 janvier 2027 ». */
export function longRange(start: string, end: string, locale: string): string {
  const format = (key: string, pattern: string) => formatDate(parseDate(key), pattern, locale);
  if (start === end) return `le ${format(start, 'd MMMM y')}`;
  if (start.slice(0, 4) !== end.slice(0, 4)) return `du ${format(start, 'd MMMM y')} au ${format(end, 'd MMMM y')}`;
  return start.slice(0, 7) === end.slice(0, 7)
    ? `du ${format(start, 'd')} au ${format(end, 'd MMMM y')}`
    : `du ${format(start, 'd MMMM')} au ${format(end, 'd MMMM y')}`;
}

/** « le 25 décembre », « du 10 au 13 juin », « du 28 mai au 3 juin » ; l'année seulement à cheval sur deux années. */
export function tooltipRange(start: string, end: string, locale: string): string {
  const format = (key: string, pattern: string) => formatDate(parseDate(key), pattern, locale);
  if (start.slice(0, 4) !== end.slice(0, 4)) return longRange(start, end, locale);
  if (start === end) return `le ${format(start, 'd MMMM')}`;
  return start.slice(0, 7) === end.slice(0, 7)
    ? `du ${format(start, 'd')} au ${format(end, 'd MMMM')}`
    : `du ${format(start, 'd MMMM')} au ${format(end, 'd MMMM')}`;
}

/** « 2 juin », « 2 → 9 juin », « 28 mai → 3 juin » ; avec les années à cheval sur deux années. */
export function shortRange(start: string, end: string, locale: string): string {
  const format = (key: string, pattern: string) => formatDate(parseDate(key), pattern, locale);
  if (start === end) return format(start, 'd MMMM');
  if (start.slice(0, 4) !== end.slice(0, 4)) return `${format(start, 'd MMM y')} → ${format(end, 'd MMM y')}`;
  return start.slice(0, 7) === end.slice(0, 7)
    ? `${format(start, 'd')} → ${format(end, 'd MMMM')}`
    : `${format(start, 'd MMMM')} → ${format(end, 'd MMMM')}`;
}

/** Cibles d'un groupe de fermetures : « Tout le centre » ou « Aquabike, Aquagym ». */
export function targetsLabel(closures: Closure[]): string {
  return closures.map((c) => themeOf(c.activityType).label).join(', ');
}

/**
 * Infobulle : « Vacances d'été — Aquabike, Aquagym, du 10 au 13 juin ». Les fermetures de même motif et mêmes
 * dates sont réunies ; les autres sont séparées par « ; ».
 */
export function closureTooltip(closures: Closure[], locale: string): string {
  return mergeClosures(closures)
    .map((m) => `${m.reason} — ${targetsLabel(m.closures)}, ${tooltipRange(m.startDate, m.endDate, locale)}`)
    .join(' ; ');
}

/** Nom accessible complet : « Vacances d'été, Aquabike, Aquagym, du 10 au 13 juin 2027 ». */
export function closureLabel(closures: Closure[], locale: string): string {
  const first = closures[0];
  return `${first.reason}, ${targetsLabel(closures)}, ${longRange(first.startDate, first.endDate, locale)}`;
}
