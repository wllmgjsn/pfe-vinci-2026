import { TestBed } from '@angular/core/testing';
import { HomeActivitiesComponent, type HomeActivity } from './home-activities';

const activites: readonly HomeActivity[] = [
  {
    nom: 'Aquabike',
    accroche: 'Une activité dynamique.',
    description: 'Une séance guidée dans l’eau.',
    atouts: ['Sans impact'],
    public: 'Tous niveaux.',
    image: 'accueil/aquabike.svg',
    alt: 'Illustration aquabike',
  },
  {
    nom: 'Aquagym',
    accroche: 'Une activité douce.',
    description: 'Des mouvements adaptés.',
    atouts: ['Mobilité'],
    public: '60 ans et plus.',
    image: 'accueil/aquagym.svg',
    alt: 'Illustration aquagym',
  },
];

describe('HomeActivitiesComponent', () => {
  it('keeps exactly one activity expanded and updates its accessible panel state', () => {
    const fixture = TestBed.createComponent(HomeActivitiesComponent);
    fixture.componentRef.setInput('activites', activites);
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const buttons = page.querySelectorAll<HTMLButtonElement>('.activity-trigger');
    const panels = page.querySelectorAll<HTMLElement>('.activity-panel-content');

    expect(buttons[0].getAttribute('aria-expanded')).toBe('true');
    expect(panels[0].hasAttribute('inert')).toBe(false);

    buttons[1].click();
    fixture.detectChanges();

    expect(page.querySelectorAll('.activity-trigger[aria-expanded="true"]')).toHaveLength(1);
    expect(buttons[1].getAttribute('aria-expanded')).toBe('true');
    expect(panels[0].getAttribute('aria-hidden')).toBe('true');
    expect(panels[0].hasAttribute('inert')).toBe(true);
    expect(panels[1].getAttribute('aria-hidden')).toBe('false');
    expect(panels[1].hasAttribute('inert')).toBe(false);
    expect(panels[1].textContent).toContain('Des mouvements adaptés.');
  });
});
