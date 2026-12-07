import { ActivityPlan } from '../../core/subscription-plan-api.service';
import { Subscription } from '../../core/subscription-api.service';
import { endDate, orderLines } from './order-dates';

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
  it('enchaîne les formules d’une même activité', () => {
    const lines = orderLines([plan(1), plan(2)], [], [], '2026-12-05');

    expect(lines[0].startDate).toBe('2026-12-05');
    expect(lines[0].endDate).toBe('2027-01-09');
    expect(lines[1].startDate).toBe('2027-01-10');
    expect(lines.map((line) => line.queued)).toEqual([false, true]);
  });

  it('enchaîne aussi deux exemplaires de la même formule', () => {
    const same = plan(1);

    const lines = orderLines([same, same], [], [], '2026-12-05');

    expect(lines[0].endDate).toBe('2027-01-09');
    expect(lines[1].startDate).toBe('2027-01-10');
    expect(lines[1].endDate).toBe('2027-02-14');
  });

  it('ne lie ni les autres activités ni les séances uniques', () => {
    const selected = [
      plan(1),
      plan(2, { validityDuration: 0 }),
      plan(3, { activityType: 'Aquagym' }),
    ];

    const lines = orderLines(selected, [], [], '2026-12-05');

    expect(lines[1].startDate).toBe('2026-12-05');
    expect(lines[1].endDate).toBe('2026-12-05');
    expect(lines[2].startDate).toBe('2026-12-05');
  });

  it('place une séance unique au jour choisi', () => {
    const oneOff = plan(1, { validityDuration: 0 });

    const lines = orderLines([oneOff, oneOff], [], [], '2026-12-05', [undefined, '2026-12-12']);

    expect(lines.map((line) => line.startDate)).toEqual(['2026-12-05', '2026-12-12']);
    expect(lines[1].endDate).toBe('2026-12-12');
  });

  it('commence après les abonnements en cours et en attente', () => {
    const current = [
      { activityType: 'Aquabike', planName: 'Formule 1', status: 'Active', endDate: '2026-12-31' },
      { activityType: 'Aquabike', planName: 'Formule 1', status: 'Upcoming', endDate: null },
    ] as Subscription[];

    const lines = orderLines([plan(2)], current, [plan(1)], '2026-12-05');

    // En attente : du 01/01 au 05/02.
    expect(lines[0].startDate).toBe('2027-02-06');
  });

  it('borne les mois à la fin du mois, comme le backend', () => {
    const monthly = plan(1, { validityDuration: 1, durationUnit: 'Month' });

    expect(endDate(monthly, '2027-01-31')).toBe('2027-02-28');
  });
});
