import { afterNextRender, Component, computed, ElementRef, inject, input, viewChild } from '@angular/core';

/** Each bubble's offset from the centre in rem, its diameter, and its starting position. */
const BULLES = [
  { x: -10, y: -4, taille: 3, delai: 0.4 },
  { x: 8, y: -6, taille: 1.6, delai: 0.55 },
  { x: 11, y: 0.5, taille: 3.6, delai: 0.45 },
  { x: 7, y: 5.5, taille: 1.2, delai: 0.65 },
  { x: -8, y: 4.5, taille: 2.2, delai: 0.5 },
  { x: -12.5, y: 1, taille: 0.9, delai: 0.7 },
];

const ROLES: Record<string, string> = {
  Admin: 'Administrateur',
  Student: 'Étudiant',
};

/** Animated welcome screen: the intro starts centred, moves left, then the projected content appears on its right. */
@Component({
  selector: 'app-welcome',
  templateUrl: './welcome.html',
  styleUrl: './welcome.css',
  host: { class: 'accueil', '[class.immobile]': '!animated()' },
})
export class Welcome {
  protected readonly bulles = BULLES;
  readonly firstName = input.required<string>();
  readonly role = input.required<string>();
  /** Without animation, the content is shown at once and the bubbles are hidden. */
  readonly animated = input(true);

  protected readonly roleLabel = computed(() => ROLES[this.role()] ?? this.role());

  private readonly hote = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly intro = viewChild.required<ElementRef<HTMLElement>>('intro');
  private readonly scene = viewChild.required<ElementRef<HTMLElement>>('scene');

  constructor() {
    // Runs before the first paint, so the intro is already centred when it appears.
    afterNextRender(() => {
      if (!this.animated()) return;
      const hote = this.hote.nativeElement;
      const intro = this.intro().nativeElement;
      // Measure everything before writing: setting --depart moves the intro.
      const page = hote.getBoundingClientRect();
      const position = intro.getBoundingClientRect();
      const scene = this.scene().nativeElement.getBoundingClientRect();
      const depart = page.left + page.width / 2 - (position.left + position.width / 2);
      intro.style.setProperty('--depart', `${depart}px`);

      // The bubbles stay around the logo's starting point.
      hote.style.setProperty('--centre-x', `${scene.left + scene.width / 2 + depart - page.left}px`);
      hote.style.setProperty('--centre-y', `${scene.top + scene.height / 2 - page.top}px`);
    });
  }
}
