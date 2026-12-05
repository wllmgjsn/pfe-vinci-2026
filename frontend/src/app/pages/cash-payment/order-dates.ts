import { ActivityPlan } from '../../core/subscription-plan-api.service';
import { Subscription } from '../../core/subscription-api.service';

export interface OrderLine {
  plan: ActivityPlan;
  /** 'YYYY-MM-DD' ; une séance unique commence et finit le jour choisi. */
  startDate: string;
  endDate: string;
  /** Attend la fin du précédent : les dates sont alors les plus tardives possibles. */
  queued: boolean;
}

/** Même calcul que SubscriptionQueue.ComputeEndDate côté backend. */
export function endDate(plan: ActivityPlan, start: string): string {
  const [year, month, day] = start.split('-').map(Number);
  if (plan.durationUnit === 'Week') {
    return toIso(Date.UTC(year, month - 1, day + 7 * plan.validityDuration));
  }
  // Un 31 janvier plus un mois donne le dernier jour de février.
  const lastDay = new Date(Date.UTC(year, month + plan.validityDuration, 0)).getUTCDate();
  return toIso(Date.UTC(year, month - 1 + plan.validityDuration, Math.min(day, lastDay)));
}

/**
 * Les formules d'une même activité se suivent : chacune commence le lendemain de la fin
 * de la précédente, après les abonnements que le client a déjà.
 */
export function orderLines(
  selected: ActivityPlan[],
  current: Subscription[],
  catalogue: ActivityPlan[],
  today: string,
  /** Jour choisi par position dans la commande, pour les séances uniques ; aujourd'hui par défaut. */
  oneOffDates: (string | undefined)[] = [],
): OrderLine[] {
  const nextStart = new Map<string, string>();

  const firstFreeDay = (activity: string): string => {
    const own = current.filter((subscription) => subscription.activityType === activity);
    const find = (name: string) =>
      catalogue.find((plan) => plan.activityType === activity && plan.name === name);
    let start = today;
    for (const subscription of own) {
      const plan = find(subscription.planName);
      if (
        subscription.status === 'Active' &&
        plan?.validityDuration !== 0 &&
        subscription.endDate
      ) {
        const after = nextDay(subscription.endDate);
        if (after > start) start = after;
      }
    }
    // Les abonnements en attente n'ont pas encore de dates : elles sont estimées.
    for (const subscription of own.filter((item) => item.status === 'Upcoming')) {
      const plan = find(subscription.planName);
      if (plan) start = nextDay(endDate(plan, start));
    }
    return start;
  };

  return selected.map((plan, index) => {
    if (plan.validityDuration === 0) {
      const day = oneOffDates[index] ?? today;
      return { plan, startDate: day, endDate: day, queued: false };
    }

    const start = nextStart.get(plan.activityType) ?? firstFreeDay(plan.activityType);
    const end = endDate(plan, start);
    nextStart.set(plan.activityType, nextDay(end));
    return { plan, startDate: start, endDate: end, queued: start > today };
  });
}

function nextDay(date: string): string {
  const [year, month, day] = date.split('-').map(Number);
  return toIso(Date.UTC(year, month - 1, day + 1));
}

function toIso(time: number): string {
  return new Date(time).toISOString().slice(0, 10);
}
