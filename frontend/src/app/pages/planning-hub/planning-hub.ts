import { Component, signal } from '@angular/core';
import { Closures } from '../closures/closures';
import { Planning } from '../planning/planning';
import { TimeSlots } from '../time-slots/time-slots';

type PlanningTab = 'semaine-type' | 'planning' | 'fermetures';

/**
 * UC13 : un seul onglet pour la semaine type (créneaux) et le planning (séances datées).
 * Les deux écrans restent chargés : changer d'onglet ne perd pas le brouillon du planning.
 */
@Component({
  imports: [Closures, Planning, TimeSlots],
  templateUrl: './planning-hub.html',
  styles: [':host { display: block; width: 100%; }', '.onglets { margin-bottom: 1rem; }'],
})
export class PlanningHub {
  protected readonly tabs: { id: PlanningTab; label: string }[] = [
    { id: 'semaine-type', label: 'Semaine type' },
    { id: 'planning', label: 'Planning des séances' },
    { id: 'fermetures', label: 'Fermetures' },
  ];
  protected readonly tab = signal<PlanningTab>('semaine-type');
}
