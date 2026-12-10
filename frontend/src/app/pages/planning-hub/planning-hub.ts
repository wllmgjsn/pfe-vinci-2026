import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { PlanningCoverageBanner } from '../../shared/planning-coverage-banner/planning-coverage-banner';
import { Closures } from '../closures/closures';
import { Planning } from '../planning/planning';
import { TimeSlots } from '../time-slots/time-slots';

type PlanningTab = 'semaine-type' | 'planning' | 'fermetures';

/**
 * UC13: one tab for the typical week (time slots) and the schedule (dated sessions).
 * Both views stay loaded so switching between them preserves the schedule draft.
 * `?onglet=planning` opens a given tab, for example from the UC46 reminder.
 */
@Component({
  imports: [Closures, Planning, PlanningCoverageBanner, TimeSlots],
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

  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  constructor() {
    this.route.queryParamMap.pipe(takeUntilDestroyed()).subscribe((params) => {
      const requested = this.tabs.find((t) => t.id === params.get('onglet'));
      if (requested) this.tab.set(requested.id);
    });
  }

  protected select(tab: PlanningTab): void {
    void this.router.navigate([], { relativeTo: this.route, queryParams: { onglet: tab }, replaceUrl: true });
  }
}
