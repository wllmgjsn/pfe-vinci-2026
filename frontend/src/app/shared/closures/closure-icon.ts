import { Component, computed, input } from '@angular/core';
import { ClosureTarget, themeOf } from './closure-theme';

/** Icône Tabler d'une cible de fermeture, dans sa couleur. Décorative : le texte voisin porte l'information. */
@Component({
  selector: 'app-closure-icon',
  template: `
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      stroke-width="2"
      stroke-linecap="round"
      stroke-linejoin="round"
      focusable="false"
    >
      @for (path of theme().paths; track $index) {
        <path [attr.d]="path" />
      }
    </svg>
  `,
  styles: [':host { display: inline-flex; flex: none; width: 1em; height: 1em; } svg { width: 100%; height: 100%; }'],
  host: {
    'aria-hidden': 'true',
    '[class]': 'theme().icon',
    '[style.color]': 'theme().color',
  },
})
export class ClosureIcon {
  readonly target = input<ClosureTarget>(null);

  protected readonly theme = computed(() => themeOf(this.target()));
}
