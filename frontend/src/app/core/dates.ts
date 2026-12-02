/** Dates locales au format 'YYYY-MM-DD' : comparables comme des chaînes, sans piège de fuseau. */
const pad = (n: number) => String(n).padStart(2, '0');

export function iso(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
}

export function toDate(date: string, heure = '00:00'): Date {
  const [y, m, d] = date.split('-').map(Number);
  const [h, min] = heure.split(':').map(Number);
  return new Date(y, m - 1, d, h, min);
}

export function addDays(date: string, n: number): string {
  const d = toDate(date);
  d.setDate(d.getDate() + n);
  return iso(d);
}

/** 1 = lundi … 7 = dimanche. */
export function weekday(date: string): number {
  return toDate(date).getDay() || 7;
}

export function monday(date: string): string {
  return addDays(date, 1 - weekday(date));
}

export const JOURS = ['Lundi', 'Mardi', 'Mercredi', 'Jeudi', 'Vendredi', 'Samedi', 'Dimanche'];

export function formatDate(date: string): string {
  return toDate(date).toLocaleDateString('fr-BE', {
    weekday: 'short',
    day: 'numeric',
    month: 'short',
    year: 'numeric',
  });
}

export function formatDateTime(isoDateTime: string): string {
  return new Date(isoDateTime).toLocaleString('fr-BE', { dateStyle: 'short', timeStyle: 'short' });
}

/** Date de Pâques (algorithme de Meeus). */
function easter(year: number): string {
  const a = year % 19;
  const b = Math.floor(year / 100);
  const c = year % 100;
  const h =
    (19 * a + b - Math.floor(b / 4) - Math.floor((b - Math.floor((b + 8) / 25) + 1) / 3) + 15) % 30;
  const l = (32 + 2 * (b % 4) + 2 * Math.floor(c / 4) - h - (c % 4)) % 7;
  const m = Math.floor((a + 11 * h + 22 * l) / 451);
  const n = h + l - 7 * m + 114;
  return `${year}-${pad(Math.floor(n / 31))}-${pad((n % 31) + 1)}`;
}

/** Jours fériés légaux belges (R10). */
export function jourFerie(date: string): string | null {
  const year = Number(date.slice(0, 4));
  const fixes: Record<string, string> = {
    '01-01': 'Nouvel An',
    '05-01': 'Fête du Travail',
    '07-21': 'Fête nationale',
    '08-15': 'Assomption',
    '11-01': 'Toussaint',
    '11-11': 'Armistice',
    '12-25': 'Noël',
  };
  const paques = easter(year);
  if (date === addDays(paques, 1)) return 'Lundi de Pâques';
  if (date === addDays(paques, 39)) return 'Ascension';
  if (date === addDays(paques, 50)) return 'Lundi de Pentecôte';
  return fixes[date.slice(5)] ?? null;
}
