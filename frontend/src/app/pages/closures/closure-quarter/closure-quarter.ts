import { Component, input, output } from '@angular/core';
import { Closure } from '../../../core/closure-api.service';
import { ClosureSelection } from '../../../shared/closures/closure-calendar';
import { ClosureMiniMonth } from '../closure-mini-month/closure-mini-month';

/** Trois mini-calendriers côte à côte (empilés sur mobile), avec les icônes des activités fermées. */
@Component({
  selector: 'app-closure-quarter',
  imports: [ClosureMiniMonth],
  templateUrl: './closure-quarter.html',
  styleUrl: './closure-quarter.css',
})
export class ClosureQuarter {
  /** Premiers jours des trois mois du trimestre. */
  readonly months = input.required<Date[]>();
  readonly closures = input<Closure[]>([]);

  readonly closureSelect = output<ClosureSelection>();
  readonly monthClick = output<Date>();
}
