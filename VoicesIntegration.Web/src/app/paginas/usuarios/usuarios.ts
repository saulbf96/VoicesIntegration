import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal, TemplateRef, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatMenuModule } from '@angular/material/menu';
import { MatSelectModule } from '@angular/material/select';
import { RouterLink } from '@angular/router';
import {
  LucideChevronLeft, LucideChevronRight, LucideCopy, LucideEllipsisVertical, LucideKeyRound, LucideLockOpen, LucideLogOut,
  LucidePencil, LucideSearch, LucideUserCheck, LucideUserPlus, LucideUserX, LucideX,
} from '@lucide/angular';
import { firstValueFrom } from 'rxjs';
import { confirmar } from '../../compartido/confirmar';
import { fmt, fmtFecha, fmtHora12, iniciales, mensajeError, paginas, plural } from '../../core/formato';
import { EstadoMantenimiento, PaginaPermiso, Rol, Usuario } from '../../core/modelos';
import { SesionService } from '../../core/sesion.service';

const ROLES: { valor: Rol; texto: string; desc: string }[] = [
  { valor: 'ADMIN', texto: 'Administrador', desc: 'Recuperar, usuarios (operadores y consulta), auditoría y diagnósticos. Solo root los crea.' },
  { valor: 'OPERADOR', texto: 'Operador', desc: 'Recuperar: subir reportes, insertar y cancelar.' },
  { valor: 'CONSULTA', texto: 'Consulta', desc: 'Solo ver: historial, estado y días con faltantes.' },
];
const ROL_TEXTO: Record<string, string> = { ROOT: 'Root', ADMIN: 'Administrador', OPERADOR: 'Operador', CONSULTA: 'Consulta' };
const PAGINAS: { valor: PaginaPermiso; texto: string; soloAdmin: boolean }[] = [
  { valor: 'RECUPERAR', texto: 'Recuperar', soloAdmin: false },
  { valor: 'USUARIOS', texto: 'Usuarios', soloAdmin: true },
  { valor: 'AUDITORIA', texto: 'Auditoría', soloAdmin: true },
];

interface Formulario { id: number | null; usuario: string; nombre: string; correo: string; rol: Rol; paginas: PaginaPermiso[]; activo: boolean; esRoot: boolean }
type Accion = 'restablecer' | 'desactivar' | 'activar' | 'cerrar' | 'desbloquear';
type FiltroEstado = '' | 'activos' | 'bloqueados' | 'desactivados';

@Component({
  selector: 'app-usuarios',
  imports: [
    FormsModule, RouterLink, MatDialogModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatMenuModule,
    LucideUserPlus, LucideSearch, LucideEllipsisVertical, LucidePencil, LucideKeyRound, LucideLockOpen, LucideLogOut,
    LucideUserX, LucideUserCheck, LucideX, LucideCopy, LucideChevronLeft, LucideChevronRight,
  ],
  templateUrl: './usuarios.html',
  styleUrl: './usuarios.scss',
})
export class UsuariosPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly dialog = inject(MatDialog);
  protected readonly sesion = inject(SesionService);
  protected readonly PAGINAS = PAGINAS;
  protected readonly FILTRO_ROLES: { valor: Rol; texto: string }[] = [{ valor: 'ROOT', texto: 'Root' }, ...ROLES];
  protected readonly fmt = fmt;
  protected readonly fmtFecha = fmtFecha;
  protected readonly fmtHora12 = fmtHora12;
  protected readonly iniciales = iniciales;
  protected readonly plural = plural;

  private readonly cajonTpl = viewChild.required<TemplateRef<unknown>>('cajon');
  private readonly temporalTpl = viewChild.required<TemplateRef<unknown>>('dlgTemporal');
  private cajonRef: MatDialogRef<unknown> | null = null;

  // Root asigna cualquier rol; un administrador solo operadores y consulta
  protected readonly ROLES = computed(() => this.sesion.esRoot() ? ROLES : ROLES.filter(r => r.valor !== 'ADMIN'));

  protected readonly usuarios = signal<Usuario[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly aviso = signal<string | null>(null);
  protected readonly q = signal('');
  protected readonly filtroRol = signal<'' | Rol>('');
  protected readonly filtroEstado = signal<FiltroEstado>('');
  protected readonly pagina = signal(1);
  protected readonly porPagina = signal(20);

  protected readonly form = signal<Formulario | null>(null);
  protected readonly errorForm = signal<string | null>(null);
  protected readonly guardando = signal(false);
  protected readonly temporal = signal<{ usuario: string; contrasena: string; nuevo: boolean } | null>(null);
  protected readonly copiado = signal(false);

  // Mantenimiento (solo root)
  protected readonly mant = signal<EstadoMantenimiento | null>(null);
  protected mensajeMant = '';
  protected readonly errorMant = signal<string | null>(null);

  protected readonly filtrados = computed(() => {
    const q = this.q().trim().toLowerCase(), r = this.filtroRol(), e = this.filtroEstado();
    return this.usuarios().filter(u =>
      (!q || u.usuario.includes(q) || u.nombre.toLowerCase().includes(q) || (u.correo ?? '').toLowerCase().includes(q))
      && (!r || u.rol === r)
      && (!e || (e === 'activos' && u.activo && !u.bloqueado) || (e === 'bloqueados' && u.bloqueado) || (e === 'desactivados' && !u.activo)));
  });
  protected readonly paginasTotal = computed(() => Math.max(1, Math.ceil(this.filtrados().length / this.porPagina())));
  protected readonly visibles = computed(() => {
    const p = Math.min(this.pagina(), this.paginasTotal()), n = this.porPagina();
    return this.filtrados().slice((p - 1) * n, p * n);
  });
  protected readonly listaPaginas = computed(() => paginas(Math.min(this.pagina(), this.paginasTotal()), this.paginasTotal()));
  protected readonly rango = computed(() => {
    const t = this.filtrados().length, p = Math.min(this.pagina(), this.paginasTotal()), n = this.porPagina();
    return { desde: t ? (p - 1) * n + 1 : 0, hasta: Math.min(p * n, t), total: t };
  });
  protected readonly resumen = computed(() => {
    const us = this.usuarios();
    return { total: us.length, activos: us.filter(u => u.activo && !u.bloqueado).length, bloqueados: us.filter(u => u.bloqueado).length };
  });
  protected readonly hayFiltros = computed(() => !!(this.q().trim() || this.filtroRol() || this.filtroEstado()));

  ngOnInit(): void {
    void this.cargar();
    if (this.sesion.esRoot()) void this.cargarMant();
  }

  protected rolTexto(r: string): string { return ROL_TEXTO[r] ?? r; }
  protected paginaTexto(p: string): string { return PAGINAS.find(x => x.valor === p)?.texto ?? p; }
  protected esYo(u: Usuario): boolean { return u.id === this.sesion.usuario()?.id; }
  protected rolAdministra(r: Rol): boolean { return r === 'ADMIN' || r === 'ROOT'; }

  // Lo mismo que valida la API: a root solo lo toca root; a un administrador solo root (o él mismo para su nombre/correo)
  protected puedeTocar(u: Usuario): boolean {
    if (this.sesion.esRoot()) return true;
    if (u.rol === 'ROOT') return false;
    if (u.rol === 'ADMIN') return this.esYo(u);
    return true;
  }
  protected puedeBloquear(u: Usuario): boolean { return this.puedeTocar(u) && !this.esYo(u) && u.rol !== 'ROOT'; }

  protected estado(u: Usuario): { texto: string; clase: string } {
    if (!u.activo) return { texto: 'Desactivado', clase: '' };
    if (u.bloqueado) return { texto: `Bloqueado hasta ${fmtHora12(u.bloqueadoHasta)}`, clase: 'error' };
    return { texto: 'Activo', clase: 'ok' };
  }
  protected notaEstado(u: Usuario): string | null {
    if (u.debeCambiar) return 'Contraseña temporal (debe cambiarla)';
    if (u.intentosFallidos > 0 && !u.bloqueado) return `${plural(u.intentosFallidos, 'intento fallido', 'intentos fallidos')}`;
    return null;
  }

  protected filtrar<T>(s: { set(v: T): void }, v: T): void { s.set(v); this.pagina.set(1); }
  protected limpiarFiltros(): void { this.q.set(''); this.filtroRol.set(''); this.filtroEstado.set(''); this.pagina.set(1); }

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.usuarios.set(await firstValueFrom(this.http.get<Usuario[]>('/api/usuarios/')));
      this.error.set(null);
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  /* ---------- Cajón de alta / edición ---------- */
  protected nuevo(): void {
    this.abrirCajon({ id: null, usuario: '', nombre: '', correo: '', rol: 'OPERADOR', paginas: ['RECUPERAR'], activo: true, esRoot: false });
  }

  protected editar(u: Usuario): void {
    this.abrirCajon({ id: u.id, usuario: u.usuario, nombre: u.nombre, correo: u.correo ?? '', rol: u.rol, paginas: [...u.paginas], activo: u.activo, esRoot: u.rol === 'ROOT' });
  }

  private abrirCajon(f: Formulario): void {
    this.errorForm.set(null);
    this.form.set(f);
    this.cajonRef = this.dialog.open(this.cajonTpl(), {
      panelClass: 'cajon', position: { right: '0', top: '0' }, height: '100%', width: '460px', maxWidth: '100vw',
      autoFocus: '.cajon-cuerpo input:not([disabled])', ariaLabelledBy: 'f-titulo',   // el primer campo editable (al editar, el nombre)
    });
    this.cajonRef.afterClosed().subscribe(() => { this.form.set(null); this.cajonRef = null; });
  }

  protected cerrarCajon(): void { this.cajonRef?.close(); }

  protected cambiarRol(rol: Rol): void {
    // Usuarios y Auditoría solo para administradores
    this.form.update(f => f ? { ...f, rol, paginas: this.rolAdministra(rol) ? f.paginas : f.paginas.filter(p => p === 'RECUPERAR') } : f);
  }

  protected alternarPagina(p: PaginaPermiso, v: boolean): void {
    this.form.update(f => f ? { ...f, paginas: v ? [...new Set([...f.paginas, p])] : f.paginas.filter(x => x !== p) } : f);
  }

  protected paginaBloqueada(f: Formulario, p: (typeof PAGINAS)[number]): boolean {
    if (f.esRoot) return true;
    if (p.soloAdmin && !this.rolAdministra(f.rol)) return true;
    // No te quites a ti mismo la página de Usuarios
    return p.valor === 'USUARIOS' && f.id === this.sesion.usuario()?.id;
  }

  protected async guardar(): Promise<void> {
    const f = this.form(); if (!f || this.guardando()) return;
    if (!f.esRoot && !f.paginas.length) { this.errorForm.set('Marca al menos una página a la que pueda entrar.'); return; }
    this.guardando.set(true); this.errorForm.set(null);
    try {
      if (f.id === null) {
        const r = await firstValueFrom(this.http.post<{ usuario: Usuario; contrasenaTemporal: string }>('/api/usuarios/',
          { usuario: f.usuario.trim(), nombre: f.nombre.trim(), correo: f.correo.trim() || null, rol: f.rol, paginas: f.paginas }));
        this.cerrarCajon();
        this.mostrarTemporal({ usuario: r.usuario.usuario, contrasena: r.contrasenaTemporal, nuevo: true });
      } else {
        await firstValueFrom(this.http.put<Usuario>(`/api/usuarios/${f.id}`,
          { nombre: f.nombre.trim(), correo: f.correo.trim() || null, rol: f.rol, paginas: f.paginas, activo: f.activo }));
        this.cerrarCajon();
        this.aviso.set(`Usuario ${f.usuario} actualizado.`);
        if (f.id === this.sesion.usuario()?.id) await this.sesion.cargar();
      }
      await this.cargar();
    } catch (e) { this.errorForm.set(mensajeError(e)); }
    finally { this.guardando.set(false); }
  }

  /* ---------- Acciones del menú ⋮ ---------- */
  private textoConfirmacion(tipo: Accion, u: Usuario): { titulo: string; texto: string; ok: string; peligro: boolean } {
    const n = `${u.nombre} (${u.usuario})`;
    switch (tipo) {
      case 'restablecer': return { titulo: '¿Restablecer la contraseña?', ok: 'Restablecer', peligro: true,
        texto: `Se genera una contraseña temporal para ${n}. Sus sesiones abiertas se cierran y deberá cambiarla al entrar. También se quita el bloqueo por intentos.` };
      case 'desactivar': return { titulo: '¿Desactivar el usuario?', ok: 'Desactivar', peligro: true,
        texto: `${n} ya no podrá entrar y sus sesiones abiertas se cierran en menos de un minuto. Puedes volver a activarlo después.` };
      case 'activar': return { titulo: '¿Activar de nuevo?', ok: 'Activar', peligro: false, texto: `${n} podrá volver a entrar con su contraseña.` };
      case 'cerrar': return { titulo: '¿Cerrar sus sesiones?', ok: 'Cerrar sesiones', peligro: true,
        texto: `Se cierran todas las sesiones abiertas de ${n}. Podrá volver a entrar con su contraseña.` };
      case 'desbloquear': return { titulo: '¿Quitar el bloqueo?', ok: 'Desbloquear', peligro: false,
        texto: `${n} está bloqueado por intentos fallidos. Al quitarlo podrá intentar entrar de nuevo.` };
    }
  }

  protected async accion(tipo: Accion, u: Usuario): Promise<void> {
    if (this.guardando()) return;
    if (!await confirmar(this.dialog, this.textoConfirmacion(tipo, u))) return;
    this.guardando.set(true); this.error.set(null); this.aviso.set(null);
    try {
      switch (tipo) {
        case 'restablecer': {
          const r = await firstValueFrom(this.http.post<{ contrasenaTemporal: string }>(`/api/usuarios/${u.id}/restablecer`, {}));
          this.mostrarTemporal({ usuario: u.usuario, contrasena: r.contrasenaTemporal, nuevo: false });
          break;
        }
        case 'desactivar':
        case 'activar':
          await firstValueFrom(this.http.put(`/api/usuarios/${u.id}`,
            { nombre: u.nombre, correo: u.correo, rol: u.rol, paginas: u.paginas, activo: tipo === 'activar' }));
          this.aviso.set(tipo === 'activar' ? `${u.usuario} puede volver a entrar.` : `${u.usuario} ya no puede entrar.`);
          break;
        case 'cerrar':
          await firstValueFrom(this.http.post(`/api/usuarios/${u.id}/cerrar-sesiones`, {}));
          this.aviso.set(`Sesiones de ${u.usuario} cerradas.`);
          break;
        case 'desbloquear':
          await firstValueFrom(this.http.post(`/api/usuarios/${u.id}/desbloquear`, {}));
          this.aviso.set(`${u.usuario} desbloqueado.`);
          break;
      }
      await this.cargar();
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.guardando.set(false); }
  }

  /* ---------- Contraseña temporal (se muestra una sola vez) ---------- */
  private mostrarTemporal(t: { usuario: string; contrasena: string; nuevo: boolean }): void {
    this.temporal.set(t); this.copiado.set(false);
    this.dialog.open(this.temporalTpl(), { width: '440px', maxWidth: 'calc(100vw - 32px)', disableClose: true, ariaLabelledBy: 't-titulo' })
      .afterClosed().subscribe(() => { this.temporal.set(null); this.copiado.set(false); });
  }

  protected async copiar(texto: string): Promise<void> {
    try { await navigator.clipboard.writeText(texto); this.copiado.set(true); setTimeout(() => this.copiado.set(false), 2000); }
    catch { /* el texto se puede seleccionar a mano */ }
  }

  protected campo<K extends keyof Formulario>(k: K, v: Formulario[K]): void { this.form.update(f => f ? { ...f, [k]: v } : f); }

  /* ---------- Mantenimiento (root) ---------- */
  private async cargarMant(): Promise<void> {
    try {
      const m = await firstValueFrom(this.http.get<EstadoMantenimiento>('/api/mantenimiento/'));
      this.mant.set(m);
      this.mensajeMant = m.mensaje ?? '';
    } catch (e) { this.errorMant.set(mensajeError(e)); }
  }

  protected async cambiarMant(activo: boolean): Promise<void> {
    if (this.guardando()) return;
    const ok = await confirmar(this.dialog, activo
      ? { titulo: '¿Activar mantenimiento?', ok: 'Activar', peligro: true,
          texto: 'Todos menos root salen de la pantalla en unos segundos y verán el mensaje. Las cargas que ya están insertando siguen solas.' }
      : { titulo: '¿Apagar mantenimiento?', ok: 'Apagar', texto: 'Todos los usuarios activos podrán volver a entrar.' });
    if (!ok) return;
    this.guardando.set(true); this.errorMant.set(null);
    try {
      const m = await firstValueFrom(this.http.put<EstadoMantenimiento>('/api/mantenimiento/', { activo, mensaje: this.mensajeMant.trim() || null }));
      this.mant.set(m);
      this.aviso.set(activo ? 'Mantenimiento activado: solo root puede usar la pantalla.' : 'Mantenimiento apagado: todos pueden volver a entrar.');
      await this.sesion.cargar();
    } catch (e) { this.errorMant.set(mensajeError(e)); }
    finally { this.guardando.set(false); }
  }
}
