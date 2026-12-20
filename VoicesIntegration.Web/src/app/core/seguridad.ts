import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { PaginaPermiso } from './modelos';
import { SesionService } from './sesion.service';

const SEGURO = ['GET', 'HEAD', 'OPTIONS'];
const SIN_REDIRIGIR = ['/api/auth/login', '/api/auth/contrasena', '/api/auth/logout', '/api/auth/sesion', '/api/auth/vista'];

// 1) Manda el token anti-CSRF en los POST/PUT/DELETE a /api.
// 2) Si la API dice 401 (sesión vencida o cerrada) lleva al login.
// 3) Si dice 503 "En mantenimiento" lleva a la página de mantenimiento.
// 4) Si el token anti-CSRF ya no vale (la página quedó abierta mucho tiempo) recarga la sesión.
export const seguridadInterceptor: HttpInterceptorFn = (req, next) => {
  const sesion = inject(SesionService);
  const router = inject(Router);
  const esApi = req.url.startsWith('/api/') || req.url.startsWith('/health');

  if (esApi && !SEGURO.includes(req.method) && sesion.csrf) {
    req = req.clone({ setHeaders: { 'X-XSRF-TOKEN': sesion.csrf } });
  }

  return next(req).pipe(catchError((e: unknown) => {
    if (esApi && e instanceof HttpErrorResponse) {
      const ruta = req.url.split('?')[0];
      const titulo = (e.error as { title?: string } | null)?.title;
      if (e.status === 401 && !SIN_REDIRIGIR.includes(ruta)) {
        sesion.terminada('Tu sesión terminó (por tiempo sin usar o la cerró un administrador). Vuelve a entrar.');
        const volver = router.url.startsWith('/login') ? undefined : router.url;
        void router.navigate(['/login'], { queryParams: volver ? { volver } : {} });
      } else if (e.status === 503 && titulo === 'En mantenimiento' && ruta !== '/api/auth/login') {
        void sesion.cargar().finally(() => router.navigate(['/mantenimiento']));
      } else if (e.status === 400 && titulo === 'Token de seguridad inválido') {
        void sesion.cargar();
      }
    }
    return throwError(() => e);
  }));
};

// Rutas que piden sesión. Si debe cambiar la contraseña, solo puede ir a /cambiar-contrasena.
// Con mantenimiento, solo root pasa.
export const sesionGuard: CanActivateFn = async (_route, state) => {
  const sesion = inject(SesionService);
  const router = inject(Router);
  let s;
  try { s = await sesion.asegurar(); }
  catch { return router.createUrlTree(['/login']); }
  if (!s.autenticado) return router.createUrlTree(['/login'], { queryParams: { volver: state.url } });
  if (s.mantenimiento.activo && s.usuario?.rol !== 'ROOT') return router.createUrlTree(['/mantenimiento']);
  if (s.usuario?.debeCambiar && !state.url.startsWith('/cambiar-contrasena')) return router.createUrlTree(['/cambiar-contrasena']);
  return true;
};

// Rutas por página permitida: data: { pagina: 'USUARIOS' }. Si no la tiene, ni la ve: va a su primera página.
export const paginaGuard: CanActivateFn = route => {
  const sesion = inject(SesionService);
  const pagina = route.data['pagina'] as PaginaPermiso | undefined;
  if (!pagina || sesion.tienePagina(pagina)) return true;
  const inicio = sesion.inicio();
  return inject(Router).createUrlTree([inicio === '/' + pagina.toLowerCase() ? '/sin-acceso' : inicio]);
};

// '' y rutas desconocidas: a la primera página que tenga
export const inicioGuard: CanActivateFn = async () => {
  const sesion = inject(SesionService);
  const router = inject(Router);
  try { const s = await sesion.asegurar(); if (!s.autenticado) return router.createUrlTree(['/login']); }
  catch { return router.createUrlTree(['/login']); }
  return router.createUrlTree([sesion.inicio()]);
};

// /login: si ya entró, va directo a la pantalla
export const invitadoGuard: CanActivateFn = async () => {
  const sesion = inject(SesionService);
  try { const s = await sesion.asegurar(); if (s.autenticado) return inject(Router).createUrlTree([sesion.inicio()]); }
  catch { /* sin servidor: se queda en login y ahí se avisa */ }
  return true;
};
