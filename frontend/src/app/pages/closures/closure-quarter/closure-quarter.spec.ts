import { TestBed } from '@angular/core/testing';
import { Closure } from '../../../core/closure-api.service';
import { ClosureQuarter } from './closure-quarter';

const aquapower: Closure = {
  id: 1,
  startDate: '2027-05-03',
  endDate: '2027-05-04',
  reason: 'Matériel',
  activityType: 'Aquapower',
};

const centre: Closure = { id: 2, startDate: '2027-06-01', endDate: '2027-06-01', reason: 'Vidange', activityType: null };

describe('ClosureQuarter', () => {
  it('shows three months with activity icons instead of rings, and no list', () => {
    const fixture = TestBed.createComponent(ClosureQuarter);
    fixture.componentRef.setInput('months', [new Date(2027, 3, 1), new Date(2027, 4, 1), new Date(2027, 5, 1)]);
    fixture.componentRef.setInput('closures', [aquapower, centre]);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const closed = Array.from(root.querySelectorAll<HTMLButtonElement>('button.jour'));

    expect(root.querySelectorAll('app-closure-mini-month').length).toBe(3);
    expect(root.querySelector('ul, .ligne-fermeture')).toBeNull();
    expect(closed.length).toBe(3);
    expect(closed[0].querySelector('app-closure-icon')?.className).toBe('ti-barbell');
    expect(closed[0].querySelector('app-day-mark')?.classList).not.toContain('activites');
    expect(closed[2].querySelector('app-day-mark')?.classList).toContain('centre');
    expect(closed[2].querySelector('app-closure-icon')).toBeNull();
  });
});
