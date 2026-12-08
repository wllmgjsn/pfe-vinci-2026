import { ActivityPlan } from '../../core/subscription-plan-api.service';

export interface OrderLine {
  plan: ActivityPlan;
  /** Jour de la séance unique, 'YYYY-MM-DD' ; null pour une formule, sans date avant réservation. */
  date: string | null;
}

export function orderLines(
  selected: ActivityPlan[],
  today: string,
  /** Jour choisi par position dans la commande, pour les séances uniques ; aujourd'hui par défaut. */
  oneOffDates: (string | undefined)[] = [],
): OrderLine[] {
  return selected.map((plan, index) => ({
    plan,
    date: plan.validityDuration === 0 ? (oneOffDates[index] ?? today) : null,
  }));
}
