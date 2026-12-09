import { Component, input, output } from '@angular/core';
import { Closure } from '../../../core/closure-api.service';
import { ClosureSelection } from '../../../shared/closures/closure-calendar';
import { ClosureMiniMonth } from '../closure-mini-month/closure-mini-month';

/** Three mini calendars side by side, stacked on mobile, with icons for closed activities. */
@Component({
  selector: 'app-closure-quarter',
  imports: [ClosureMiniMonth],
  templateUrl: './closure-quarter.html',
  styleUrl: './closure-quarter.css',
})
export class ClosureQuarter {
  /** First day of each of the three months in the quarter. */
  readonly months = input.required<Date[]>();
  readonly closures = input<Closure[]>([]);

  readonly closureSelect = output<ClosureSelection>();
  readonly monthClick = output<Date>();
}
