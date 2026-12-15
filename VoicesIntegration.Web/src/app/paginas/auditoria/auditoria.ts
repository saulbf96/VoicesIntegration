import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, OnInit, signal, TemplateRef, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { LucideChevronLeft, LucideChevronRight, LucideDownload, LucideSearch, LucideX } from '@lucide/angular';
import { firstValueFrom } from 'rxjs';
import { fmt, fmtFecha, isoLocal, mensajeError, paginas } from '../../core/formato';
import { Pagina, RegistroAuditoria } from '../../core/modelos';

// Nombre entendible de cada acción
const ACCIONES: Record<string, string> = {
  LOGIN_OK: 'Entró', LOGIN_FALLIDO: 'Intento de entrada fallido', LOGIN_BLOQUEADO: 'Intento con usuario bloqueado',
  LOGOUT: 'Salió (botón Salir)', SESION_EXPIRADA: 'Sesión cerrada por inactividad', PAGINA_VISTA: 'Abrió una página',
  SESION_CERRADA: 'Sesión cerrada por el sistema', ACCESO_NEGADO: 'Acceso negado', CONTRASENA_CAMBIADA: 'Cambió su contraseña',
  ROOT_CREADO: 'Root creado (script)', ROOT_RESTABLECIDO: 'Root restablecido (script)',
  USUARIO_CREADO: 'Usuario creado', USUARIO_EDITADO: 'Usuario editado', USUARIO_BLOQUEADO: 'Usuario desactivado', USUARIO_ACTIVADO: 'Usuario activado',
  CONTRASENA_RESTABLECIDA: 'Contraseña restablecida', USUARIO_DESBLOQUEADO: 'Usuario desbloqueado', SESIONES_CERRADAS: 'Sesiones cerradas',
  RECUPERACION_SUBIDA: 'Subió un reporte', RECUPERACION_INSERTAR: 'Insertó faltantes', RECUPERACION_CANCELADA: 'Canceló una carga',
  RECUPERACION_DETENIDA: 'Detuvo una inserción', DIAGNOSTICO_BD: 'Diagnóstico de base', CORREO_PRUEBA: 'Correo de prueba',
  MANTENIMIENTO_ACTIVADO: 'Mantenimiento activado', MANTENIMIENTO_DESACTIVADO: 'Mantenimiento apagado',
  AUDITORIA_EXPORTADA: 'Exportó la auditoría',
};
const RESULTADO_TEXTO: Record<string, string> = { OK: 'Correcto', FALLO: 'Falló', NEGADO: 'Negado' };
// Acciones de rutina: punto gris (así lo importante resalta)
const RUTINA = new Set(['PAGINA_VISTA', 'LOGOUT', 'SESION_EXPIRADA']);

interface Filtro { desde: Date | null; hasta: Date | null; usuario: string; accion: string; resultado: string; q: string; page: number; size: number }
const hoy = () => { const d = new Date(); d.setHours(0, 0, 0, 0); return d; };
const VACIO = (): Filtro => ({ desde: hoy(), hasta: hoy(), usuario: '', accion: '', resultado: '', q: '', page: 1, size: 20 });

@Component({
  selector: 'app-auditoria',
  imports: [
    FormsModule, MatDialogModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatDatepickerModule,
    LucideDownload, LucideSearch, LucideX, LucideChevronLeft, LucideChevronRight,
  ],
  templateUrl: './auditoria.html',
  styleUrl: './auditoria.scss',
})
export class AuditoriaPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly dialog = inject(MatDialog);
  protected readonly fmt = fmt;
  protected readonly fmtFecha = fmtFecha;
  protected readonly hoy = hoy();

  private readonly panelTpl = viewChild.required<TemplateRef<unknown>>('panel');
  private panelRef: MatDialogRef<unknown> | null = null;

  protected readonly F = signal<Filtro>(VACIO());
  protected readonly items = signal<RegistroAuditoria[]>([]);
  protected readonly total = signal(0);
  protected readonly acciones = signal<string[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly cargando = signal(false);
  protected readonly exportando = signal(false);
  protected readonly detalle = signal<RegistroAuditoria | null>(null);
  private qT: ReturnType<typeof setTimeout> | undefined;

  protected readonly paginasTotal = computed(() => Math.max(1, Math.ceil(this.total() / this.F().size)));
  protected readonly listaPaginas = computed(() => paginas(this.F().page, this.paginasTotal()));
  protected readonly rango = computed(() => {
    const f = this.F(), t = this.total();
    return { desde: t ? (f.page - 1) * f.size + 1 : 0, hasta: Math.min(f.page * f.size, t) };
  });
  protected readonly soloRoot = computed(() => this.F().usuario.trim().toLowerCase() === 'root');
  protected readonly accionesOrdenadas = computed(() => [...this.acciones()].sort((a, b) => this.accionTexto(a).localeCompare(this.accionTexto(b), 'es')));
  protected readonly hayFiltros = computed(() => {
    const f = this.F(), v = VACIO();
    return !!(f.usuario.trim() || f.accion || f.resultado || f.q.trim())
      || f.desde?.getTime() !== v.desde?.getTime() || f.hasta?.getTime() !== v.hasta?.getTime();
  });

  constructor() { inject(DestroyRef).onDestroy(() => { clearTimeout(this.qT); this.panelRef?.close(); }); }

  ngOnInit(): void {
    void firstValueFrom(this.http.get<string[]>('/api/auditoria/acciones')).then(a => this.acciones.set(a)).catch(() => undefined);
    void this.cargar();
  }

  protected accionTexto(a: string): string { return ACCIONES[a] ?? a; }
  protected resultadoTexto(r: string): string { return RESULTADO_TEXTO[r] ?? r; }
  protected esRoot(u: string | null): boolean { return (u ?? '').toLowerCase() === 'root'; }

  // Color del punto: rojo si falló, ámbar si se negó, gris si es de rutina, verde lo demás
  protected punto(r: RegistroAuditoria): string {
    if (r.resultado === 'FALLO') return 'error';
    if (r.resultado === 'NEGADO') return 'aviso';
    return RUTINA.has(r.accion) ? '' : 'ok';
  }

  // Navegador corto: "Chrome 131 · Windows"
  protected navegador(ua: string | null): string {
    if (!ua) return '—';
    const v = (re: RegExp) => re.exec(ua)?.[1];
    const nav = v(/Edg\/(\d+)/) ? 'Edge ' + v(/Edg\/(\d+)/)
      : v(/Chrome\/(\d+)/) ? 'Chrome ' + v(/Chrome\/(\d+)/)
      : v(/Firefox\/(\d+)/) ? 'Firefox ' + v(/Firefox\/(\d+)/)
      : /Safari\//.test(ua) ? 'Safari' : /curl|python|powershell/i.test(ua) ? 'Script' : 'Otro';
    const so = /Windows/.test(ua) ? 'Windows' : /Android/.test(ua) ? 'Android' : /iPhone|iPad/.test(ua) ? 'iOS' : /Mac OS/.test(ua) ? 'Mac' : /Linux/.test(ua) ? 'Linux' : '';
    return so ? `${nav} · ${so}` : nav;
  }

  private parametros(conPagina: boolean): HttpParams {
    const f = this.F();
    let p = new HttpParams();
    if (conPagina) p = p.set('page', f.page).set('size', f.size);
    if (f.desde) p = p.set('desde', isoLocal(f.desde));
    if (f.hasta) p = p.set('hasta', isoLocal(f.hasta));
    for (const k of ['usuario', 'accion', 'resultado', 'q'] as const) if (f[k].trim()) p = p.set(k, f[k].trim());
    return p;
  }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      const r = await firstValueFrom(this.http.get<Pagina<RegistroAuditoria>>('/api/auditoria/', { params: this.parametros(true) }));
      this.total.set(r.total); this.items.set(r.items); this.error.set(null);
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  protected filtrar(c: Partial<Filtro>): void { this.F.update(f => ({ ...f, page: 1, ...c })); void this.cargar(); }
  protected irA(page: number): void { this.F.update(f => ({ ...f, page })); void this.cargar(); }

  protected escribir(c: Partial<Filtro>): void {
    this.F.update(f => ({ ...f, ...c }));
    clearTimeout(this.qT);
    this.qT = setTimeout(() => this.filtrar({}), 350);
  }

  // El rango se aplica cuando están las dos fechas (o se borraron las dos)
  protected cambioRango(c: Partial<Filtro>): void {
    this.F.update(f => ({ ...f, ...c }));
    const f = this.F();
    if ((f.desde && f.hasta) || (!f.desde && !f.hasta)) this.filtrar({});
  }

  protected alternarRoot(): void { this.filtrar({ usuario: this.soloRoot() ? '' : 'root' }); }
  protected limpiar(): void { this.F.update(f => ({ ...VACIO(), size: f.size })); void this.cargar(); }
  protected todasLasFechas(): void { this.filtrar({ desde: null, hasta: null }); }

  /* ---------- Exportar CSV (mismos filtros) ---------- */
  protected async exportar(): Promise<void> {
    if (this.exportando()) return;
    this.exportando.set(true); this.error.set(null);
    try {
      const r = await firstValueFrom(this.http.get('/api/auditoria/csv', { params: this.parametros(false), responseType: 'blob', observe: 'response' }));
      const nombre = /filename="?([^";]+)"?/.exec(r.headers.get('Content-Disposition') ?? '')?.[1] ?? 'auditoria.csv';
      const url = URL.createObjectURL(r.body!);
      const a = document.createElement('a');
      a.href = url; a.download = nombre; a.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (e) { this.error.set('No se pudo exportar: ' + mensajeError(e)); }
    finally { this.exportando.set(false); }
  }

  /* ---------- Panel lateral con el detalle ---------- */
  protected abrir(r: RegistroAuditoria): void {
    this.detalle.set(r);
    if (this.panelRef) return;
    this.panelRef = this.dialog.open(this.panelTpl(), {
      panelClass: 'cajon', position: { right: '0', top: '0' }, height: '100%', width: '440px', maxWidth: '100vw',
      ariaLabelledBy: 'd-titulo', autoFocus: 'dialog',
    });
    this.panelRef.afterClosed().subscribe(() => { this.panelRef = null; this.detalle.set(null); });
  }

  protected cerrarPanel(): void { this.panelRef?.close(); }
}
