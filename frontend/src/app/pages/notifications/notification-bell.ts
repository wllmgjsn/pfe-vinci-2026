import { DatePipe } from '@angular/common';
import { Component, effect, ElementRef, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { filter, interval } from 'rxjs';
import { AccountApi } from '../../core/account-api.service';
import { Notifications } from '../../core/notifications.service';

/** Header bell: badge with new notifications and a dropdown of the latest ones. */
@Component({
  selector: 'app-notification-bell',
  imports: [DatePipe, RouterLink],
  templateUrl: './notification-bell.html',
  styleUrl: './notification-bell.css',
  host: {
    '(document:click)': 'closeIfOutside($event)',
    '(document:keydown.escape)': 'open.set(false)',
  },
})
export class NotificationBell {
  private readonly element = inject(ElementRef<HTMLElement>);
  protected readonly notifications = inject(Notifications);
  protected readonly open = signal(false);

  constructor() {
    const session = inject(AccountApi).current;
    // Load when a user signs in, then after each page change, every 15 s and each time the bell is opened.
    effect(() => {
      if (session()) this.notifications.load();
      else this.notifications.clear();
    });
    inject(Router)
      .events.pipe(filter((event) => event instanceof NavigationEnd))
      .subscribe(() => {
        if (session()) this.notifications.load();
      });
    // Actions that stay on the same page (a closure, a cancellation…) show up within 15 s.
    interval(15_000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => {
        if (session()) this.notifications.load();
      });
  }

  protected toggle(): void {
    this.open.update((open) => !open);
    if (this.open()) this.notifications.load(() => this.notifications.markAllSeen());
  }

  protected closeIfOutside(event: Event): void {
    if (!this.element.nativeElement.contains(event.target as Node)) this.open.set(false);
  }
}