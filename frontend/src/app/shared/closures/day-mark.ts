import { Component, input } from '@angular/core';

/** Fermeture d'un jour : aucune, tout le centre (pastille pleine) ou certaines activités (anneau). */
export type DayClosureMark = 'none' | 'centre' | 'activities';

/**
 * Chiffre d'un jour du calendrier. Tout le centre : pastille pleine pétrole ; certaines activités : anneau pétrole
 * (vue Année) ; aujourd'hui : contour pointillé, distinct de l'anneau.
 */
@Component({
  selector: 'app-day-mark',
  template: `{{ day() }}`,
  styleUrl: './day-mark.css',
  host: {
    '[class.centre]': "mark() === 'centre'",
    '[class.activites]': "mark() === 'activities'",
    '[class.aujourdhui]': 'today()',
    '[class.passe]': 'past()',
  },
})
export class DayMark {
  readonly day = input.required<number>();
  readonly mark = input<DayClosureMark>('none');
  readonly today = input(false);
  readonly past = input(false);
}
