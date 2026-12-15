import { Routes } from '@angular/router';
import { inicioGuard, invitadoGuard, paginaGuard, sesionGuard } from './core/seguridad';

export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [inicioGuard], children: [] },
  {
    path: 'login', canActivate: [invitadoGuard], title: 'Entrar · Voices',
    loadComponent: () => import('./paginas/login/login').then(m => m.LoginPage),
  },
  {
    path: 'mantenimiento', title: 'En mantenimiento · Voices',
    loadComponent: () => import('./paginas/mantenimiento/mantenimiento').then(m => m.MantenimientoPage),
  },
  {
    path: '', canActivate: [sesionGuard],
    loadComponent: () => import('./shell/shell').then(m => m.Shell),
    children: [
      {
        path: 'cambiar-contrasena', title: 'Cambiar contraseña · Voices',
        loadComponent: () => import('./paginas/cambiar-contrasena/cambiar-contrasena').then(m => m.CambiarContrasenaPage),
      },
      {
        path: 'recuperar', canActivate: [paginaGuard], data: { pagina: 'RECUPERAR' }, title: 'Recuperar llamadas y mensajes · Voices',
        loadComponent: () => import('./paginas/recuperar/recuperar').then(m => m.RecuperarPage),
      },
      {
        path: 'usuarios', canActivate: [paginaGuard], data: { pagina: 'USUARIOS' }, title: 'Usuarios · Voices',
        loadComponent: () => import('./paginas/usuarios/usuarios').then(m => m.UsuariosPage),
      },
      {
        path: 'auditoria', canActivate: [paginaGuard], data: { pagina: 'AUDITORIA' }, title: 'Auditoría · Voices',
        loadComponent: () => import('./paginas/auditoria/auditoria').then(m => m.AuditoriaPage),
      },
      {
        path: 'sin-acceso', title: 'Sin acceso · Voices',
        loadComponent: () => import('./paginas/mantenimiento/mantenimiento').then(m => m.SinAccesoPage),
      },
    ],
  },
  { path: '**', canActivate: [inicioGuard], children: [] },
];
