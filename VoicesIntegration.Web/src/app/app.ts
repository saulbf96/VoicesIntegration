import { Component, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatDialog } from '@angular/material/dialog';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
export class App {
  constructor() {
    // Sesión cerrada o mantenimiento: se cierran las ventanas abiertas (si no, tapan el login)
    const dialog = inject(MatDialog);
    inject(Router).events.pipe(filter(e => e instanceof NavigationEnd), takeUntilDestroyed())
      .subscribe(e => { if (/^\/(login|mantenimiento)\b/.test(e.urlAfterRedirects)) dialog.closeAll(); });
  }
}
