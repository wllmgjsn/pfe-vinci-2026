import { TestBed } from '@angular/core/testing';
import { Closure } from '../../core/closure-api.service';
import { ClosureChip } from './closure-chip';

const aquabike: Closure = { id: 1, startDate: '2027-07-01', endDate: '2027-07-31', reason: 'Vacances d’été', activityType: 'Aquabike' };
const aquagym: Closure = { ...aquabike, id: 2, activityType: 'Aquagym' };

function render(inputs: Record<string, unknown>) {
  const fixture = TestBed.createComponent(ClosureChip);
  for (const [name, value] of Object.entries(inputs)) fixture.componentRef.setInput(name, value);
  fixture.detectChanges();
  return fixture.nativeElement as HTMLElement;
}

describe('ClosureChip', () => {
  it('shows every target of merged closures with its icon and a shared stripe', () => {
    const chip = render({ closures: [aquabike, aquagym] });

    expect(chip.querySelector('.texte')?.textContent).toBe('Vacances d’été · Aquabike, Aquagym');
    expect(Array.from(chip.querySelectorAll('app-closure-icon')).map((i) => i.className)).toEqual(['ti-bike', 'ti-swimming']);
    expect((chip.querySelector('.lisere') as HTMLElement).style.background).toContain('linear-gradient');
  });

  it('shows the building icon for the whole centre', () => {
    const chip = render({ closures: [{ ...aquabike, activityType: null }] });

    expect(chip.querySelector('.texte')?.textContent).toBe('Vacances d’été · Tout le centre');
    expect(chip.querySelector('app-closure-icon')?.className).toBe('ti-building');
  });
});
