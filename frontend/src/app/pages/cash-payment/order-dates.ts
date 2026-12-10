import { ActivityPlan } from '../../core/subscription-plan-api.service';

export interface OrderLine {
  plan: ActivityPlan;
  /** Day of the one-off session in 'YYYY-MM-DD'. Null for a pack, which has no date before booking. */
  date: string | null;
}

export function orderLines(
  selected: ActivityPlan[],
  today: string,
  /** Selected day for each one-off by order position, defaulting to today. */
  oneOffDates: (string | undefined)[] = [],
): OrderLine[] {
  return selected.map((plan, index) => ({
    plan,
    date: plan.validityDuration === 0 ? (oneOffDates[index] ?? today) : null,
  }));
}
