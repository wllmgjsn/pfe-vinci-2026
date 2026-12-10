import { registerLocaleData } from '@angular/common';
import localeFrBe from '@angular/common/locales/fr-BE';
import { LOCALE_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Closure } from '../../core/closure-api.service';
import { ClosureActionEvent, ClosureMenu } from './closure-menu';

registerLocaleData(localeFrBe);

const upcoming: Closure = { id: 1, startDate: '2099-07-01', endDate: '2099-07-31', reason: 'Travaux', activityType: 'Aquagym' };
const past: Closure = { id: 2, startDate: '2020-01-01', endDate: '2020-01-02', reason: 'Gel', activityType: null };

function render(closures: Closure[]) {
  TestBed.configureTestingModule({ providers: [{ provide: LOCALE_ID, useValue: 'fr-BE' }] });
  const fixture = TestBed.createComponent(ClosureMenu);
  fixture.componentRef.setInput('closures', closures);
  fixture.detectChanges();
  return fixture;
}

describe('ClosureMenu', () => {
  it('offers every action for an upcoming closure and only Dupliquer for a past one', () => {
    const fixture = render([upcoming, past]);
    const groups = Array.from<HTMLElement>(fixture.nativeElement.querySelectorAll('.fermeture'));

    expect(groups.map((g) => Array.from(g.querySelectorAll('button')).map((b) => b.textContent?.trim()))).toEqual([
      ['Modifier', 'Dupliquer', 'Supprimer'],
      ['Dupliquer'],
    ]);
    expect(groups[0].querySelector('button')?.getAttribute('aria-label')).toBe(
      'Modifier : Travaux, Aquagym, du 1 au 31 juillet 2099',
    );
  });

  it('emits the chosen action with its closure', () => {
    const fixture = render([upcoming]);
    const events: ClosureActionEvent[] = [];
    fixture.componentInstance.action.subscribe((e) => events.push(e));

    (fixture.nativeElement.querySelectorAll('button')[2] as HTMLButtonElement).click();

    expect(events).toEqual([{ action: 'remove', closure: upcoming }]);
  });
});
