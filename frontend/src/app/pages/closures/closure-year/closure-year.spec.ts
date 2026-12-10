import { registerLocaleData } from '@angular/common';
import localeFrBe from '@angular/common/locales/fr-BE';
import { LOCALE_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Closure } from '../../../core/closure-api.service';
import { ClosureSelection } from '../../../shared/closures/closure-calendar';
import { ClosureYear } from './closure-year';

registerLocaleData(localeFrBe);

const aquagym: Closure = {
  id: 1,
  startDate: '2027-04-20',
  endDate: '2027-05-10',
  reason: 'Travaux',
  activityType: 'Aquagym',
};

const aquabike: Closure = {
  id: 2,
  startDate: '2027-04-20',
  endDate: '2027-05-10',
  reason: 'Travaux',
  activityType: 'Aquabike',
};

const christmas: Closure = {
  id: 3,
  startDate: '2027-12-24',
  endDate: '2027-12-26',
  reason: 'Noël',
  activityType: null,
};

function render() {
  TestBed.configureTestingModule({ providers: [{ provide: LOCALE_ID, useValue: 'fr-BE' }] });
  const fixture = TestBed.createComponent(ClosureYear);
  fixture.componentRef.setInput('year', 2027);
  fixture.componentRef.setInput('closures', [aquagym, aquabike, christmas]);
  fixture.detectChanges();
  return fixture;
}

function closedDay(fixture: ReturnType<typeof render>, month: number, day: string): HTMLButtonElement {
  const months = fixture.nativeElement.querySelectorAll('app-closure-mini-month');
  return Array.from<HTMLButtonElement>(months[month].querySelectorAll('button.jour')).find(
    (b) => b.querySelector('app-day-mark')?.textContent?.trim() === day,
  )!;
}

describe('ClosureYear', () => {
  it('shows twelve months, a filled mark for the whole centre and a ring for some activities', () => {
    const fixture = render();

    expect(fixture.nativeElement.querySelectorAll('app-closure-mini-month').length).toBe(12);
    expect(fixture.nativeElement.querySelectorAll('button.jour').length).toBe(21 + 3);

    const christmasEve = closedDay(fixture, 11, '24');
    expect(christmasEve.querySelector('app-day-mark')?.classList).toContain('centre');
    expect(christmasEve.querySelector('app-closure-icon')).toBeNull();

    const both = closedDay(fixture, 3, '22');
    expect(both.querySelector('app-day-mark')?.classList).toContain('activites');
    expect(both.getAttribute('aria-label')).toBe(
      'jeudi 22 avril 2027 : Travaux — Aquabike, Aquagym, du 20 avril au 10 mai',
    );
    expect(both.querySelector('.infobulle')?.textContent).toBe('Travaux — Aquabike, Aquagym, du 20 avril au 10 mai');
  });

  it('emits every closure of the clicked day', () => {
    const fixture = render();
    const selections: ClosureSelection[] = [];
    fixture.componentInstance.closureSelect.subscribe((s) => selections.push(s));
    const day = closedDay(fixture, 3, '22');

    day.click();

    expect(selections).toEqual([{ closures: [aquabike, aquagym], trigger: day }]);
  });
});
