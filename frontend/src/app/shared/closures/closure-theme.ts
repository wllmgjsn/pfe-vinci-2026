import { Activity } from '../../core/schedule-api.service';

/** Cible d'une fermeture : une activité, ou null pour tout le centre. */
export type ClosureTarget = Activity | null;

/** Apparence d'une cible : libellé, couleur (variable CSS de styles.css) et icône Tabler outline. */
export interface TargetTheme {
  label: string;
  color: string;
  icon: string;
  /** Tracés SVG de l'icône Tabler (viewBox 0 0 24 24, contour). */
  paths: readonly string[];
}

/** Source unique de l'apparence des fermetures, pour toutes les vues. */
export const CLOSURE_THEME: Readonly<Record<'centre' | Activity, TargetTheme>> = {
  centre: {
    label: 'Tout le centre',
    color: 'var(--tout-centre)',
    icon: 'ti-building',
    paths: [
      'M3 21l18 0',
      'M9 8l1 0',
      'M9 12l1 0',
      'M9 16l1 0',
      'M14 8l1 0',
      'M14 12l1 0',
      'M14 16l1 0',
      'M5 21v-16a2 2 0 0 1 2 -2h10a2 2 0 0 1 2 2v16',
    ],
  },
  Aquabike: {
    label: 'Aquabike',
    color: 'var(--aquabike)',
    icon: 'ti-bike',
    paths: [
      'M2 18a3 3 0 1 0 6 0a3 3 0 1 0 -6 0',
      'M16 18a3 3 0 1 0 6 0a3 3 0 1 0 -6 0',
      'M12 19l0 -4l-3 -3l5 -4l2 3l3 0',
      'M16 5a1 1 0 1 0 2 0a1 1 0 1 0 -2 0',
    ],
  },
  Aquagym: {
    label: 'Aquagym',
    color: 'var(--aquagym)',
    icon: 'ti-swimming',
    paths: [
      'M15 9a1 1 0 1 0 2 0a1 1 0 1 0 -2 0',
      'M6 11l4 -2l3.5 3l-1.5 2',
      'M3 16.75a2.4 2.4 0 0 0 1 .25a2.4 2.4 0 0 0 2 -1a2.4 2.4 0 0 1 2 -1a2.4 2.4 0 0 1 2 1a2.4 2.4 0 0 0 2 1a2.4 2.4 0 0 0 2 -1a2.4 2.4 0 0 1 2 -1a2.4 2.4 0 0 1 2 1a2.4 2.4 0 0 0 2 1a2.4 2.4 0 0 0 1 -.25',
    ],
  },
  Aquapower: {
    label: 'Aquapower',
    color: 'var(--aquapower)',
    icon: 'ti-barbell',
    paths: [
      'M2 12h1',
      'M6 8h-2a1 1 0 0 0 -1 1v6a1 1 0 0 0 1 1h2',
      'M6 7v10a1 1 0 0 0 1 1h1a1 1 0 0 0 1 -1v-10a1 1 0 0 0 -1 -1h-1a1 1 0 0 0 -1 1',
      'M9 12h6',
      'M15 7v10a1 1 0 0 0 1 1h1a1 1 0 0 0 1 -1v-10a1 1 0 0 0 -1 -1h-1a1 1 0 0 0 -1 1',
      'M18 8h2a1 1 0 0 1 1 1v6a1 1 0 0 1 -1 1h-2',
      'M22 12h-1',
    ],
  },
};

export function themeOf(target: ClosureTarget): TargetTheme {
  return CLOSURE_THEME[target ?? 'centre'];
}
