import { afterNextRender, Component, ElementRef, inject, input, LOCALE_ID, output } from '@angular/core';
import { Closure } from '../../core/closure-api.service';
import { closureLabel, isPast } from './closure-calendar';
import { ClosureChip } from './closure-chip';

export type ClosureAction = 'edit' | 'duplicate' | 'remove';

/** Action choisie dans le menu, pour une fermeture. */
export interface ClosureActionEvent {
  action: ClosureAction;
  closure: Closure;
}

const ACTIONS: { id: ClosureAction; verb: string; paths: string[] }[] = [
  { id: 'edit', verb: 'Modifier', paths: ['M4 20h4l10.5 -10.5a2.828 2.828 0 1 0 -4 -4l-10.5 10.5v4', 'M13.5 6.5l4 4'] },
  {
    id: 'duplicate',
    verb: 'Dupliquer',
    paths: [
      'M7 9.667a2.667 2.667 0 0 1 2.667 -2.667h8.666a2.667 2.667 0 0 1 2.667 2.667v8.666a2.667 2.667 0 0 1 -2.667 2.667h-8.666a2.667 2.667 0 0 1 -2.667 -2.667z',
      'M4.012 16.737a2.005 2.005 0 0 1 -1.012 -1.737v-10c0 -1.1 .9 -2 2 -2h10c.75 0 1.158 .385 1.5 1',
    ],
  },
  {
    id: 'remove',
    verb: 'Supprimer',
    paths: ['M4 7h16', 'M10 11v6', 'M14 11v6', 'M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2 -2l1 -12', 'M9 7v-3a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v3'],
  },
];

/**
 * Menu Modifier / Dupliquer / Supprimer des fermetures choisies, identique dans toutes les vues.
 * Modifier et Supprimer sont masqués pour une fermeture passée. Le focus va sur la première action.
 */
@Component({
  selector: 'app-closure-menu',
  imports: [ClosureChip],
  templateUrl: './closure-menu.html',
  styleUrl: './closure-menu.css',
  host: {
    role: 'group',
    'aria-label': 'Actions sur les fermetures',
    '[style.top.px]': 'top()',
    '[style.left.px]': 'left()',
    '(click)': '$event.stopPropagation()',
  },
})
export class ClosureMenu {
  private readonly locale = inject(LOCALE_ID);

  readonly closures = input.required<Closure[]>();
  readonly top = input(0);
  readonly left = input(0);

  readonly action = output<ClosureActionEvent>();

  constructor() {
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    afterNextRender(() => host.querySelector('button')?.focus());
  }

  protected actionsFor(closure: Closure) {
    return isPast(closure) ? ACTIONS.filter((a) => a.id === 'duplicate') : ACTIONS;
  }

  protected label(verb: string, closure: Closure): string {
    return `${verb} : ${closureLabel([closure], this.locale)}`;
  }
}
