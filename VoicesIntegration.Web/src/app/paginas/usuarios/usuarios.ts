import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { fmtFecha, fmtHora, mensajeError } from '../../core/formato';
import { EstadoMantenimiento, PaginaPermiso, Rol, Usuario } from '../../core/modelos';
import { SesionService } from '../../core/sesion.service';

const ROLES: { valor: Rol; texto: string; desc: string }[] = [
  { valor: 'ADMIN', texto: 'Administrador', desc: 'Recuperar, usuarios (operadores y consulta), auditoría y diagnósticos. Solo root los crea.' },
  { valor: 'OPERADOR', texto: 'Operador', desc: 'Recuperar: subir reportes, insertar y cancelar.' },
  { valor: 'CONSULTA', texto: 'Consulta', desc: 'Solo ver: historial, estado y revisar días.' },
];
const ROL_TEXTO: Record<string, string> = { ROOT: 'Root', ADMIN: 'Administrador', OPERADOR: 'Operador', CONSULTA: 'Consulta' };
const PAGINAS: { valor: PaginaPermiso; texto: string; soloAdmin: boolean }[] = [
  { valor: 'RECUPERAR', texto: 'Recuperar', soloAdmin: false },
  { valor: 'USUARIOS', texto: 'Usuarios', soloAdmin: true },
  { valor: 'AUDITORIA', texto: 'Auditoría', soloAdmin: true },
];

interface Formulario { id: number | null; usuario: string; nombre: string; correo: string; rol: Rol; paginas: PaginaPermiso[]; activo: boolean; esRoot: boolean }
type Confirmacion = { tipo: 'restablecer' | 'desactivar' | 'activar' | 'cerrar' | 'desbloquear'; u: Usuario };

@Component({
  selector: 'app-usuarios',
  imports: [FormsModule, RouterLink],
  templateUrl: './usuarios.html',
  styleUrl: './usuarios.css',
})
export class UsuariosPage implements OnInit {
  private readonly http = inject(HttpClient);
  protected readonly sesion = inject(SesionService);
  protected readonly PAGINAS = PAGINAS;
  protected readonly FILTRO_ROLES: { valor: Rol; texto: string }[] = [{ valor: 'ROOT', texto: 'Root' }, ...ROLES];
  protected readonly fmtFecha = fmtFecha;
  protected readonly fmtHora = fmtHora;

  // Root asigna cualquier rol; un administrador solo operadores y consulta
  protected readonly ROLES = computed(() => this.sesion.esRoot() ? ROLES : ROLES.filter(r => r.valor !== 'ADMIN'));

  protected readonly usuarios = signal<Usuario[]>([]);
  protected readonly cargando = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly aviso = signal<string | null>(null);
  protected readonly q = signal('');
  protected readonly filtroRol = signal<'' | Rol>('');
  protected readonly filtroEstado = signal<'' | 'activos' | 'bloqueados' | 'desactivados'>('');

  protected readonly form = signal<Formulario | null>(null);
  protected readonly errorForm = signal<string | null>(null);
  protected readonly guardando = signal(false);
  protected readonly confirmar = signal<Confirmacion | null>(null);
  protected readonly temporal = signal<{ usuario: string; contrasena: string; nuevo: boolean } | null>(null);
  protected readonly copiado = signal(false);

  // Mantenimiento (solo root)
  protected readonly mant = signal<EstadoMantenimiento | null>(null);
  protected mensajeMant = '';
  protected readonly confirmarMant = signal<boolean | null>(null);
  protected readonly errorMant = signal<string | null>(null);

  protected readonly filtrados = computed(() => {
    const q = this.q().trim().toLowerCase(), r = this.filtroRol(), e = this.filtroEstado();
    return this.usuarios().filter(u =>
      (!q || u.usuario.includes(q) || u.nombre.toLowerCase().includes(q) || (u.correo ?? '').includes(q))
      && (!r || u.rol === r)
      && (!e || (e === 'activos' && u.activo && !u.bloqueado) || (e === 'bloqueados' && u.bloqueado) || (e === 'desactivados' && !u.activo)));
  });
  protected readonly resumen = computed(() => {
    const us = this.usuarios();
    return { total: us.length, activos: us.filter(u => u.activo).length, bloqueados: us.filter(u => u.bloqueado).length,
      admins: us.filter(u => (u.rol === 'ADMIN' || u.rol === 'ROOT') && u.activo).length };
  });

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

  protected async cargar(): Promise<void> {
    this.cargando.set(true);
    try {
      this.usuarios.set(await firstValueFrom(this.http.get<Usuario[]>('/api/usuarios/')));
      this.error.set(null);
    } catch (e) { this.error.set(mensajeError(e)); }
    finally { this.cargando.set(false); }
  }

  protected nuevo(): void {
    this.errorForm.set(null);
    this.form.set({ id: null, usuario: '', nombre: '', correo: '', rol: 'OPERADOR', paginas: ['RECUPERAR'], activo: true, esRoot: false });
  }

  protected editar(u: Usuario): void {
    this.errorForm.set(null);
    this.form.set({ id: u.id, usuario: u.usuario, nombre: u.nombre, correo: u.correo ?? '', rol: u.rol, paginas: [...u.paginas], activo: u.activo, esRoot: u.rol === 'ROOT' });
  }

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
        this.form.set(null);
        this.temporal.set({ usuario: r.usuario.usuario, contrasena: r.contrasenaTemporal, nuevo: true });
      } else {
        await firstValueFrom(this.http.put<Usuario>(`/api/usuarios/${f.id}`,
          { nombre: f.nombre.trim(), correo: f.correo.trim() || null, rol: f.rol, paginas: f.paginas, activo: f.activo }));
        this.form.set(null);
        this.aviso.set(`Usuario ${f.usuario} actualizado.`);
        if (f.id === this.sesion.usuario()?.id) await this.sesion.cargar();
      }
      await this.cargar();
    } catch (e) { this.errorForm.set(mensajeError(e)); }
    finally { this.guardando.set(false); }
  }

  protected pedir(tipo: Confirmacion['tipo'], u: Usuario): void { this.confirmar.set({ tipo, u }); }

  protected textoConfirmacion(c: Confirmacion): { titulo: string; texto: string; boton: string; peligro: boolean } {
    const n = `${c.u.nombre} (${c.u.usuario})`;
    switch (c.tipo) {
      case 'restablecer': return { titulo: '¿Restablecer contraseña?', boton: 'Sí, restablecer', peligro: true,
        texto: `Se genera una contraseña temporal para ${n}. Sus sesiones abiertas se cierran y deberá cambiarla al entrar. También se quita el bloqueo por intentos.` };
      case 'desactivar': return { titulo: '¿Bloquear el acceso?', boton: 'Sí, bloquear', peligro: true,
        texto: `${n} ya no podrá entrar y sus sesiones abiertas se cierran en menos de un minuto. Puedes volver a activarlo después.` };
      case 'activar': return { titulo: '¿Activar de nuevo?', boton: 'Sí, activar', peligro: false, texto: `${n} podrá volver a entrar con su contraseña.` };
      case 'cerrar': return { titulo: '¿Cerrar sus sesiones?', boton: 'Sí, cerrar sesiones', peligro: true,
        texto: `Se cierran todas las sesiones abiertas de ${n}. Podrá volver a entrar con su contraseña.` };
      case 'desbloquear': return { titulo: '¿Quitar el bloqueo?', boton: 'Sí, desbloquear', peligro: false,
        texto: `${n} está bloqueado por intentos fallidos. Al quitarlo podrá intentar entrar de nuevo.` };
    }
  }

  protected async ejecutar(): Promise<void> {
    const c = this.confirmar(); if (!c || this.guardando()) return;
    this.guardando.set(true); this.error.set(null);
    try {
      const u = c.u;
      switch (c.tipo) {
        case 'restablecer': {
          const r = await firstValueFrom(this.http.post<{ contrasenaTemporal: string }>(`/api/usuarios/${u.id}/restablecer`, {}));
          this.temporal.set({ usuario: u.usuario, contrasena: r.contrasenaTemporal, nuevo: false });
          break;
        }
        case 'desactivar':
        case 'activar':
          await firstValueFrom(this.http.put(`/api/usuarios/${u.id}`,
            { nombre: u.nombre, correo: u.correo, rol: u.rol, paginas: u.paginas, activo: c.tipo === 'activar' }));
          this.aviso.set(c.tipo === 'activar' ? `${u.usuario} puede volver a entrar.` : `${u.usuario} ya no puede entrar.`);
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
      this.confirmar.set(null);
      await this.cargar();
    } catch (e) {
      this.confirmar.set(null);
      this.error.set(mensajeError(e));
    } finally { this.guardando.set(false); }
  }

  protected async copiar(texto: string): Promise<void> {
    try { await navigator.clipboard.writeText(texto); this.copiado.set(true); setTimeout(() => this.copiado.set(false), 2000); }
    catch { /* el texto se puede seleccionar a mano */ }
  }

  protected cerrarTemporal(): void { this.temporal.set(null); this.copiado.set(false); }

  protected campo<K extends keyof Formulario>(k: K, v: Formulario[K]): void { this.form.update(f => f ? { ...f, [k]: v } : f); }

  /* ---------- Mantenimiento (root) ---------- */
  private async cargarMant(): Promise<void> {
    try {
      const m = await firstValueFrom(this.http.get<EstadoMantenimiento>('/api/mantenimiento/'));
      this.mant.set(m);
      this.mensajeMant = m.mensaje ?? '';
    } catch (e) { this.errorMant.set(mensajeError(e)); }
  }

  protected async cambiarMant(): Promise<void> {
    const activo = this.confirmarMant(); if (activo === null || this.guardando()) return;
    this.guardando.set(true); this.errorMant.set(null);
    try {
      const m = await firstValueFrom(this.http.put<EstadoMantenimiento>('/api/mantenimiento/', { activo, mensaje: this.mensajeMant.trim() || null }));
      this.mant.set(m);
      this.aviso.set(activo ? 'Mantenimiento activado: solo root puede usar la pantalla.' : 'Mantenimiento apagado: todos pueden volver a entrar.');
      await this.sesion.cargar();
    } catch (e) { this.errorMant.set(mensajeError(e)); }
    finally { this.confirmarMant.set(null); this.guardando.set(false); }
  }
}
