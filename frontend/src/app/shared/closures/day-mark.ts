import { Component, input } from '@angular/core';

/** Daily closure type: none, centre-wide (filled dot), or selected activities (ring). */
export type DayClosureMark = 'none' | 'centre' | 'activities';

/**
 * Calendar day number. Centre-wide closures use a filled teal dot and activity closures use a teal ring in the year view.
 * Today uses a separate dashed outline.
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
