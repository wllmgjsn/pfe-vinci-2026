import { Component, computed, input, output } from '@angular/core';
import { Closure } from '../../../core/closure-api.service';
import { ClosureSelection } from '../../../shared/closures/closure-calendar';
import { ClosureMiniMonth } from '../closure-mini-month/closure-mini-month';

/** Calendrier annuel sobre : douze mini-mois, 4 × 3 (2 colonnes sur mobile). */
@Component({
  selector: 'app-closure-year',
  imports: [ClosureMiniMonth],
  templateUrl: './closure-year.html',
  styleUrl: './closure-year.css',
})
export class ClosureYear {
  readonly year = input.required<number>();
  readonly closures = input<Closure[]>([]);

  readonly closureSelect = output<ClosureSelection>();
  readonly monthClick = output<Date>();

  protected readonly months = computed(() =>
    Array.from({ length: 12 }, (_, month) => new Date(this.year(), month, 1)),
  );
}
