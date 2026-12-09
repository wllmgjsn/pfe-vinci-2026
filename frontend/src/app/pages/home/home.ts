import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { HomeActivitiesComponent, type HomeActivity } from './components/home-activities/home-activities';
import { HomeHeroComponent } from './components/home-hero/home-hero';

export type { HomeActivity } from './components/home-activities/home-activities';

const ACTIVITES: readonly HomeActivity[] = [
  {
    nom: 'Aquabike',
    accroche: 'Tonifiez votre corps sans douleur, dans la bonne humeur.',
    description:
      'Un vélo, de l’eau et du rythme : échauffement progressif, séquences de cardio et de renforcement, puis étirements en douceur.',
    atouts: ['Aucun impact sur les articulations', 'Jambes tonifiées', 'Circulation stimulée'],
    public: 'Débutants comme sportifs confirmés. Séances de 45 minutes.',
    image: 'accueil/aquabike.svg',
    alt: 'Illustration d’une personne pédalant sur un vélo immergé',
  },
  {
    nom: 'Aquagym',
    accroche: 'Gardez la forme tout en douceur.',
    description:
      'Dans l’eau, le corps ne porte qu’environ 30 % de son poids : les mouvements sont plus faciles et le risque de blessure diminue.',
    atouts: ['Mobilité articulaire entretenue', 'Équilibre et coordination', 'Prévention des chutes'],
    public: 'Pensée pour les 60 ans et plus. Il n’est pas nécessaire de savoir nager.',
    image: 'accueil/aquagym.svg',
    alt: 'Illustration d’une personne levant les bras dans l’eau',
  },
  {
    nom: 'Aquapower',
    accroche: 'Repoussez vos limites dans l’eau.',
    description:
      'La version tonique de l’aquagym : la résistance de l’eau fait travailler les muscles en profondeur tout en amortissant les chocs.',
    atouts: ['Cardio et endurance', 'Jambes, abdos, bras et fessiers', 'Gainage et coordination'],
    public: 'Tous niveaux, grâce à une intensité réglable.',
    image: 'accueil/aquapower.svg',
    alt: 'Illustration d’une personne qui court dans l’eau',
  },
];

/** Public home page for signed-out visitors. */
@Component({
  imports: [HomeActivitiesComponent, HomeHeroComponent, RouterLink],
  templateUrl: './home.html',
  styleUrl: './home.css',
})
export class Home {
  protected readonly activites = ACTIVITES;
}
