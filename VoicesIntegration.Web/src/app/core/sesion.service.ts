import { HttpClient } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, Observable } from 'rxjs';
import { EstadoMantenimiento, PaginaPermiso, Rol, Sesion } from './modelos';

// Quien está dentro. El token anti-CSRF vive solo en memoria (no en cookies legibles ni en localStorage).
@Injectable({ providedIn: 'root' })
export class SesionService {
  private readonly http = inject(HttpClient);
  private readonly estado = signal<Sesion | null>(null);
  private cargando: Promise<Sesion> | null = null;

  readonly sesion = this.estado.asReadonly();
  readonly usuario = computed(() => this.estado()?.usuario ?? null);
  readonly autenticado = computed(() => !!this.estado()?.autenticado);
  readonly rol = computed<Rol | null>(() => this.usuario()?.rol ?? null);
  readonly esRoot = computed(() => this.rol() === 'ROOT');
  readonly esAdmin = computed(() => this.rol() === 'ROOT' || this.rol() === 'ADMIN');
  readonly paginas = computed<PaginaPermiso[]>(() => this.usuario()?.paginas ?? []);
  readonly puedeOperar = computed(() => ['ROOT', 'ADMIN', 'OPERADOR'].includes(this.rol() ?? ''));
  readonly mantenimiento = computed<EstadoMantenimiento>(() => this.estado()?.mantenimiento ?? { activo: false, mensaje: null, fecha: null, por: null });
  readonly minutosInactividad = computed(() => this.estado()?.minutosInactividad ?? 5);

  // Aviso para la pantalla de login (sesión vencida, cerrada por un administrador, ...)
  readonly aviso = signal<string | null>(null);

  get csrf(): string { return this.estado()?.csrf ?? ''; }

  tienePagina(p: PaginaPermiso): boolean { return this.paginas().includes(p); }

  // Primera página a la que puede entrar
  inicio(): string {
    if (this.tienePagina('RECUPERAR')) return '/recuperar';
    if (this.tienePagina('USUARIOS')) return '/usuarios';
    if (this.tienePagina('AUDITORIA')) return '/auditoria';
    return '/sin-acceso';
  }

  // Carga la sesión una vez (los guards la esperan)
  asegurar(): Promise<Sesion> {
    const s = this.estado();
    if (s) return Promise.resolve(s);
    return this.cargar();
  }

  cargar(): Promise<Sesion> {
    this.cargando ??= firstValueFrom(this.http.get<Sesion>('/api/auth/sesion'))
      .then(s => { this.estado.set(s); return s; })
      .finally(() => { this.cargando = null; });
    return this.cargando;
  }

  async login(usuario: string, contrasena: string): Promise<Sesion> {
    await this.asegurar();
    return this.guardar(this.http.post<Sesion>('/api/auth/login', { usuario, contrasena }));
  }

  // motivo 'inactividad' = la pantalla la cerró por tiempo sin usar (queda así en la auditoría)
  async logout(motivo?: 'inactividad'): Promise<void> {
    try { await this.guardar(this.http.post<Sesion>('/api/auth/logout', { motivo: motivo ?? null })); }
    catch { this.estado.set(null); }
  }

  cambiarContrasena(actual: string, nueva: string): Promise<Sesion> {
    return this.guardar(this.http.post<Sesion>('/api/auth/contrasena', { actual, nueva }));
  }

  // Auditoría: qué página abrió
  vista(pagina: string): void {
    if (this.autenticado()) this.http.post('/api/auth/vista', { pagina }).subscribe({ error: () => undefined });
  }

  // La API dijo 401: la sesión ya no sirve
  terminada(motivo: string): void {
    this.aviso.set(motivo);
    this.estado.set(null);
  }

  private async guardar(o: Observable<Sesion>): Promise<Sesion> {
    const s = await firstValueFrom(o);
    this.estado.set(s);
    return s;
  }
}
