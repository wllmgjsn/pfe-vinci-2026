import { registerLocaleData } from '@angular/common';
import localeFrBe from '@angular/common/locales/fr-BE';
import { LOCALE_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Closure } from '../../../core/closure-api.service';
import { ClosureMonth, DayClick } from './closure-month';

registerLocaleData(localeFrBe);

const holidays: Closure = {
  id: 1,
  startDate: '2027-06-04',
  endDate: '2027-06-08',
  reason: 'Vidange',
  activityType: null,
};

const aquabike: Closure = {
  id: 2,
  startDate: '2027-06-10',
  endDate: '2027-06-13',
  reason: 'Vacances d’été',
  activityType: 'Aquabike',
};

const aquagym: Closure = { ...aquabike, id: 3, activityType: 'Aquagym' };

function render(closures: Closure[]) {
  TestBed.configureTestingModule({ providers: [{ provide: LOCALE_ID, useValue: 'fr-BE' }] });
  const fixture = TestBed.createComponent(ClosureMonth);
  fixture.componentRef.setInput('month', new Date(2027, 5, 1));
  fixture.componentRef.setInput('closures', closures);
  fixture.detectChanges();
  return fixture;
}

function day(fixture: ReturnType<typeof render>, n: string): HTMLButtonElement {
  return Array.from<HTMLButtonElement>(fixture.nativeElement.querySelectorAll('.jour:not(.hors-mois)')).find(
    (d) => d.querySelector('app-day-mark')?.textContent?.trim() === n,
  )!;
}

describe('ClosureMonth', () => {
  it('marks a day closed for the whole centre with a filled number and its reason, without icons', () => {
    const fixture = render([holidays]);
    const cell = day(fixture, '5');

    expect(cell.querySelector('app-day-mark')?.classList).toContain('centre');
    expect(cell.querySelector('app-closure-icon')).toBeNull();
    expect(cell.querySelector('.motif')?.textContent).toBe('Vidange');
    expect(fixture.nativeElement.querySelector('.etiquette')).toBeNull();
  });

  it('marks a day closed for some activities with their icons, the reason and the full detail', () => {
    const fixture = render([aquagym, aquabike]);
    const cell = day(fixture, '11');

    expect(cell.querySelector('app-day-mark')?.classList).not.toContain('centre');
    expect(Array.from(cell.querySelectorAll('app-closure-icon')).map((i) => i.className)).toEqual(['ti-bike', 'ti-swimming']);
    expect(cell.querySelector('.motif')?.textContent).toBe('Vacances d’été');
    expect(cell.querySelector('.infobulle')?.textContent).toBe('Vacances d’été — Aquabike, Aquagym, du 10 au 13 juin');
    expect(cell.getAttribute('aria-label')).toBe('vendredi 11 juin 2027 : Vacances d’été — Aquabike, Aquagym, du 10 au 13 juin');
  });

  it('keeps marking a closure on the days of the neighbouring months', () => {
    const fixture = render([{ ...aquabike, startDate: '2027-05-30', endDate: '2027-06-02' }]);
    const may31 = Array.from<HTMLElement>(fixture.nativeElement.querySelectorAll('.jour.hors-mois')).find(
      (d) => d.querySelector('app-day-mark')?.textContent?.trim() === '31',
    )!;

    expect(may31.querySelector('app-closure-icon')?.className).toBe('ti-bike');
    expect(may31.querySelector('.motif')?.textContent).toBe('Vacances d’été');
  });

  it('emits the clicked day with its closures', () => {
    const fixture = render([aquagym, aquabike]);
    const clicks: DayClick[] = [];
    fixture.componentInstance.dayClick.subscribe((c) => clicks.push(c));
    const cell = day(fixture, '12');

    cell.click();

    expect(clicks).toEqual([{ key: '2027-06-12', closures: [aquabike, aquagym], trigger: cell }]);
  });
});
