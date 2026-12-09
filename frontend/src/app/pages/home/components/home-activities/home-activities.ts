import { Component, input, signal } from '@angular/core';

export interface HomeActivity {
  readonly nom: string;
  readonly accroche: string;
  readonly description: string;
  readonly atouts: readonly string[];
  readonly public: string;
  readonly image: string;
  readonly alt: string;
}

@Component({
  selector: 'app-home-activities',
  templateUrl: './home-activities.html',
  styleUrl: './home-activities.css',
})
export class HomeActivitiesComponent {
  readonly activites = input.required<readonly HomeActivity[]>();
  protected readonly activeIndex = signal(0);

  protected selectActivity(index: number): void {
    this.activeIndex.set(index);
  }
}
