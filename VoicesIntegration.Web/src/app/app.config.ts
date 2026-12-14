import { provideHttpClient, withInterceptors, withNoXsrfProtection } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideRouter, withComponentInputBinding, withInMemoryScrolling } from '@angular/router';
import { routes } from './app.routes';
import { seguridadInterceptor } from './core/seguridad';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding(), withInMemoryScrolling({ scrollPositionRestoration: 'top' })),
    // El token anti-CSRF lo pone seguridadInterceptor (viene en JSON, no en una cookie legible)
    provideHttpClient(withNoXsrfProtection(), withInterceptors([seguridadInterceptor])),
  ],
};
