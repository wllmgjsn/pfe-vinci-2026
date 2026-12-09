import { Component, computed, input } from '@angular/core';
import { Closure } from '../../core/closure-api.service';
import { targetsLabel } from './closure-calendar';
import { ClosureIcon } from './closure-icon';
import { themeOf } from './closure-theme';

/**
 * Étiquette d'un groupe de fermetures de même motif et mêmes dates (menu, liste, détail du jour) : fond très clair,
 * liseré gauche de la couleur de chaque cible, icône(s) et « motif · cible(s) ».
 * Présentationnelle : l'élément cliquable qui l'entoure porte le nom accessible.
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

  /** Liseré : la couleur de chaque cible, en bandes égales. */
  protected readonly stripe = computed(() => {
    const colors = this.closures().map((c) => themeOf(c.activityType).color);
    if (colors.length === 1) return colors[0];
    const step = 100 / colors.length;
    return `linear-gradient(${colors.map((c, i) => `${c} ${i * step}% ${(i + 1) * step}%`).join(', ')})`;
  });
}
