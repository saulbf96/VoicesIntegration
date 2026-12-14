import { HttpClient } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { fmt, fmtFecha, hoyLocal, mensajeError, paginas } from '../../core/formato';
import { Pagina, RegistroAuditoria } from '../../core/modelos';

// Nombre entendible de cada acción
const ACCIONES: Record<string, string> = {
  LOGIN_OK: 'Entró', LOGIN_FALLIDO: 'Intento de entrada fallido', LOGIN_BLOQUEADO: 'Intento con usuario bloqueado',
  LOGOUT: 'Salió (botón Salir)', SESION_EXPIRADA: 'Sesión cerrada por inactividad', PAGINA_VISTA: 'Abrió una página',
  SESION_CERRADA: 'Sesión cerrada por el sistema', ACCESO_NEGADO: 'Acceso negado', CONTRASENA_CAMBIADA: 'Cambió su contraseña',
  ROOT_CREADO: 'Root creado (script)', ROOT_RESTABLECIDO: 'Root restablecido (script)',
  USUARIO_CREADO: 'Usuario creado', USUARIO_EDITADO: 'Usuario editado', USUARIO_BLOQUEADO: 'Acceso bloqueado', USUARIO_ACTIVADO: 'Usuario activado',
  CONTRASENA_RESTABLECIDA: 'Contraseña restablecida', USUARIO_DESBLOQUEADO: 'Usuario desbloqueado', SESIONES_CERRADAS: 'Sesiones cerradas',
  RECUPERACION_SUBIDA: 'Subió un reporte', RECUPERACION_INSERTAR: 'Insertó faltantes', RECUPERACION_CANCELADA: 'Canceló una carga',
  RECUPERACION_DETENIDA: 'Detuvo una inserción', DIAGNOSTICO_BD: 'Diagnóstico de base', CORREO_PRUEBA: 'Correo de prueba',
  MANTENIMIENTO_ACTIVADO: 'Mantenimiento activado', MANTENIMIENTO_DESACTIVADO: 'Mantenimiento apagado',
};
const RESULTADO: Record<string, string> = { OK: 'ok', FALLO: 'err', NEGADO: 'run' };

interface Filtro { desde: string; hasta: string; usuario: string; accion: string; resultado: string; q: string; page: number; size: number }
const VACIO = (): Filtro => ({ desde: hoyLocal(), hasta: hoyLocal(), usuario: '', accion: '', resultado: '', q: '', page: 1, size: 20 });

@Component({
  selector: 'app-auditoria',
  imports: [FormsModule],
  templateUrl: './auditoria.html',
  styleUrl: './auditoria.css',
})
export class AuditoriaPage implements OnInit {
  private readonly http = inject(HttpClient);
  protected readonly fmt = fmt;
  protected readonly fmtFecha = fmtFecha;
  protected readonly hoy = hoyLocal;

  protected readonly F = signal<Filtro>(VACIO());
  protected readonly items = signal<RegistroAuditoria[]>([]);
  protected readonly total = signal(0);
  protected readonly acciones = signal<string[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly cargando = signal(false);
  protected readonly detalle = signal<RegistroAuditoria | null>(null);
  private qT: ReturnType<typeof setTimeout> | undefined;

  protected readonly paginasTotal = computed(() => Math.max(1, Math.ceil(this.total() / this.F().size)));
  protected readonly listaPaginas = computed(() => paginas(this.F().page, this.paginasTotal()));
  protected readonly rango = computed(() => {
    const f = this.F(), t = this.total();
    return { desde: t ? (f.page - 1) * f.size + 1 : 0, hasta: Math.min(f.page * f.size, t) };
  });

  constructor() { inject(DestroyRef).onDestroy(() => clearTimeout(this.qT)); }

  ngOnInit(): void {
    void firstValueFrom(this.http.get<string[]>('/api/auditoria/acciones')).then(a => this.acciones.set(a)).catch(() => undefined);
    void this.cargar();
  }

  protected accionTexto(a: string): string { return ACCIONES[a] ?? a; }
  protected resultadoClase(r: string): string { return RESULTADO[r] ?? 'run'; }

  // Navegador corto: "Chrome 131 · Windows"
  protected navegador(ua: string | null): string {
    if (!ua) return '—';
    const nav = /Edg\/(\d+)/.exec(ua) ? 'Edge ' + /Edg\/(\d+)/.exec(ua)![1]
      : /Chrome\/(\d+)/.exec(ua) ? 'Chrome ' + /Chrome\/(\d+)/.exec(ua)![1]
      : /Firefox\/(\d+)/.exec(ua) ? 'Firefox ' + /Firefox\/(\d+)/.exec(ua)![1]
      : /Safari\//.test(ua) ? 'Safari' : /curl|python|powershell/i.test(ua) ? 'Script' : 'Otro';
    const so = /Windows/.test(ua) ? 'Windows' : /Android/.test(ua) ? 'Android' : /iPhone|iPad/.test(ua) ? 'iOS' : /Mac OS/.test(ua) ? 'Mac' : /Linux/.test(ua) ? 'Linux' : '';
    return so ? `${nav} · ${so}` : nav;
  }

  protected async cargar(): Promise<void> {
    const f = this.F();
    const p = new URLSearchParams({ page: String(f.page), size: String(f.size) });
    (['desde', 'hasta', 'usuario', 'accion', 'resultado', 'q'] as const).forEach(k => { if (f[k].trim()) p.set(k, f[k].trim()); });
    this.cargando.set(true);
    try {
      const r = await firstValueFrom(this.http.get<Pagina<RegistroAuditoria>>(`/api/auditoria/?${p}`));
      this.total.set(r.total); this.items.set(r.items); this.error.set(null);
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  protected filtrar(c: Partial<Filtro>): void { this.F.update(f => ({ ...f, page: 1, ...c })); void this.cargar(); }

  protected escribir(c: Partial<Filtro>): void {
    this.F.update(f => ({ ...f, ...c }));
    clearTimeout(this.qT);
    this.qT = setTimeout(() => this.filtrar({}), 350);
  }

  protected limpiar(): void { this.F.set(VACIO()); void this.cargar(); }
  protected todo(): void { this.filtrar({ desde: '', hasta: '' }); }
}
