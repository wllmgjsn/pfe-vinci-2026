import { Component, computed, input } from '@angular/core';
import { Closure } from '../../core/closure-api.service';
import { targetsLabel } from './closure-calendar';
import { ClosureIcon } from './closure-icon';
import { themeOf } from './closure-theme';

/**
 * Chip for closures that share a reason and dates, shown in menus, lists, and day details.
 * It uses a pale background, a left border in each target colour, icons, and the reason and targets.
 * The surrounding interactive element supplies the accessible name.
 */
@Component({
  selector: 'app-closure-chip',
  imports: [ClosureIcon],
  template: `
    <span class="lisere" [style.background]="stripe()"></span>
    <span class="icones">
      @for (closure of closures(); track closure.id) {
        <app-closure-icon [target]="closure.activityType" />
      }
    </span>
    <span class="texte">{{ text() }}</span>
  `,
  styleUrl: './closure-chip.css',
  host: { 'aria-hidden': 'true' },
})
export class ClosureChip {
  readonly closures = input.required<Closure[]>();

  protected readonly text = computed(() => {
    const closures = this.closures();
    return `${closures[0].reason} · ${targetsLabel(closures)}`;
  });

  /** The left border shows each target colour in equal bands. */
  protected readonly stripe = computed(() => {
    const colors = this.closures().map((c) => themeOf(c.activityType).color);
    if (colors.length === 1) return colors[0];
    const step = 100 / colors.length;
    return `linear-gradient(${colors.map((c, i) => `${c} ${i * step}% ${(i + 1) * step}%`).join(', ')})`;
  });
}
