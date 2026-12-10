import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { PlanningApi, PlanningCoverage } from '../../core/planning-api.service';

/** Tells the admin from which date clients can no longer book. */
export function planningReminder(coveredUntil: string | null): string {
  if (!coveredUntil) return 'Aucune séance n’est générée : les clients ne peuvent pas réserver.';
  const [year, month, day] = coveredUntil.split('-');
  return `Les séances s’arrêtent le ${day}/${month}/${year} : après cette date, les clients ne peuvent plus réserver.`;
}

/**
 * UC46: warns the admin, on the Planning page and the dashboard, while the planning does not reach
 * the booking horizon. Shows nothing when it is long enough or when the coverage cannot be loaded.
 */
@Component({
  selector: 'app-planning-coverage-banner',
  imports: [RouterLink],
  template: `
    @if (coverage(); as current) {
      @if (!current.isSufficient) {
        <div class="bandeau" role="status">
          <p>
            <svg class="icone" viewBox="0 0 24 24" aria-hidden="true">
              <path d="M12 3 2 21h20zM12 10v5M12 18v.5" />
            </svg>
            {{ message() }}
          </p>
          <a class="bouton" routerLink="/gestion/planning" [queryParams]="{ onglet: 'planning' }">Générer le planning</a>
        </div>
      }
    }
  `,
  styles: [
    `
      .bandeau {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        justify-content: space-between;
        gap: 0.5rem 1rem;
        margin-bottom: 1rem;
        padding: 0.75rem 1rem;
        border-radius: 0.75rem;
        background: var(--fluo);
        color: var(--petrole-fonce);
      }

      .bandeau p {
        display: flex;
        align-items: center;
        gap: 0.6rem;
        flex: 1 1 18rem;
        margin: 0;
        font-weight: 600;
      }

      .icone {
        flex: none;
        width: 1.5rem;
        height: 1.5rem;
        fill: none;
        stroke: var(--danger);
        stroke-width: 2;
        stroke-linecap: round;
        stroke-linejoin: round;
      }
    `,
  ],
})
export class PlanningCoverageBanner implements OnInit {
  private readonly planningApi = inject(PlanningApi);

  protected readonly coverage = signal<PlanningCoverage | null>(null);
  protected readonly message = computed(() => planningReminder(this.coverage()?.coveredUntil ?? null));

  async ngOnInit(): Promise<void> {
    try {
      this.coverage.set(await firstValueFrom(this.planningApi.coverage()));
    } catch {
      this.coverage.set(null);
    }
  }
}
