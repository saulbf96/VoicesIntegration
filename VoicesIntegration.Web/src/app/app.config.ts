import { registerLocaleData } from '@angular/common';
import { provideHttpClient, withInterceptors, withNoXsrfProtection } from '@angular/common/http';
import localeEsMx from '@angular/common/locales/es-MX';
import { ApplicationConfig, LOCALE_ID, provideBrowserGlobalErrorListeners } from '@angular/core';
import { DateAdapter, MAT_DATE_FORMATS, MAT_DATE_LOCALE } from '@angular/material/core';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling } from '@angular/router';
import { provideLucideConfig } from '@lucide/angular';
import { routes } from './app.routes';
import { FECHA_MX_FORMATOS, FechaMxAdapter } from './core/fecha-adapter';
import { seguridadInterceptor } from './core/seguridad';

registerLocaleData(localeEsMx, 'es-MX');

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'top' })),
    // El token anti-CSRF lo pone seguridadInterceptor (viene en JSON, no en una cookie legible)
    provideHttpClient(withNoXsrfProtection(), withInterceptors([seguridadInterceptor])),
    // Español de México en toda la app; los selectores de fecha en dd/mm/aaaa
    { provide: LOCALE_ID, useValue: 'es-MX' },
    { provide: MAT_DATE_LOCALE, useValue: 'es-MX' },
    { provide: DateAdapter, useClass: FechaMxAdapter },
    { provide: MAT_DATE_FORMATS, useValue: FECHA_MX_FORMATOS },
    // Íconos Lucide: 18 px, trazo 1.5
    provideLucideConfig({ size: 18, strokeWidth: 1.5 }),
  ],
};
