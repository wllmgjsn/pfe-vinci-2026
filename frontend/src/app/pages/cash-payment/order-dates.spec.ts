import { ActivityPlan } from '../../core/subscription-plan-api.service';
import { orderLines } from './order-dates';

const plan = (id: number, over: Partial<ActivityPlan> = {}): ActivityPlan => ({
  id,
  activityType: 'Aquabike',
  name: `Formule ${id}`,
  sessionCount: 10,
  validityDuration: 5,
  durationUnit: 'Week',
  price: 110,
  ...over,
});

describe('orderLines', () => {
  it('ne donne aucune date aux formules', () => {
    const lines = orderLines([plan(1), plan(1)], '2026-12-05');

    expect(lines.map((line) => line.date)).toEqual([null, null]);
  });

  it('place une séance unique au jour choisi, aujourd’hui par défaut', () => {
    const oneOff = plan(1, { validityDuration: 0 });

    const lines = orderLines([oneOff, oneOff], '2026-12-05', [undefined, '2026-12-12']);

    expect(lines.map((line) => line.date)).toEqual(['2026-12-05', '2026-12-12']);
  });
});
