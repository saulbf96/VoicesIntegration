import { HttpClient } from '@angular/common/http';
import { Component, computed, DestroyRef, effect, inject, Injector, OnInit, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatDatepickerModule } from '@angular/material/datepicker';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatTabsModule } from '@angular/material/tabs';
import {
  LucideChevronLeft, LucideChevronRight, LucideRefreshCw, LucideSearch, LucideUpload, LucideX,
} from '@lucide/angular';
import { firstValueFrom } from 'rxjs';
import { confirmar } from '../../compartido/confirmar';
import { diaSemana, fmt, fmtDia, fmtFecha, fmtHora12, fmtPeso, mensajeError, nombreCorto, numerosEnTexto, paginas } from '../../core/formato';
import { Faltantes, Mantenimiento, Pagina, Recuperacion, ResumenDia } from '../../core/modelos';
import { SesionService } from '../../core/sesion.service';
import { AsistenteCarga, DatosAsistente } from './asistente-carga/asistente-carga';
import { DiasMes } from './dias-mes/dias-mes';
import {
  aJob, API, bloques, CargaService, enInsercion, estado, insertadasTexto, Job, mensajeJob, palabra, pctJob, puedeInsertar, textoInsertar, TIPO, Tipo,
} from './carga.service';

const ISO = (d: Date | null) => (d ? `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` : '');

interface Filtros { desde: Date | null; hasta: Date | null; tipo: string; estado: string; q: string; page: number; size: number }
const SIN_FILTROS: Omit<Filtros, 'size'> = { desde: null, hasta: null, tipo: 'all', estado: 'all', q: '', page: 1 };

@Component({
  selector: 'app-recuperar',
  imports: [
    FormsModule, MatTabsModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatDatepickerModule,
    LucideUpload, LucideRefreshCw, LucideSearch, LucideChevronLeft, LucideChevronRight, LucideX, DiasMes,
  ],
  templateUrl: './recuperar.html',
  styleUrl: './recuperar.scss',
})
export class RecuperarPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly dialog = inject(MatDialog);
  private readonly injector = inject(Injector);
  protected readonly sesion = inject(SesionService);
  protected readonly carga = inject(CargaService);

  protected readonly fmt = fmt;
  protected readonly fmtDia = fmtDia;
  protected readonly fmtPeso = fmtPeso;
  protected readonly fmtFecha = fmtFecha;
  protected readonly fmtHora12 = fmtHora12;
  protected readonly diaSemana = diaSemana;
  protected readonly nombreCorto = nombreCorto;
  protected readonly numerosEnTexto = numerosEnTexto;
  protected readonly TIPO = TIPO;
  protected readonly estado = estado;
  protected readonly mensajeJob = mensajeJob;
  protected readonly pctJob = pctJob;
  protected readonly bloques = bloques;
  protected readonly enInsercion = enInsercion;
  protected readonly puedeInsertar = puedeInsertar;
  protected readonly textoInsertar = textoInsertar;
  protected readonly insertadasTexto = insertadasTexto;
  protected readonly hoy = new Date();

  // Mantenimiento: no se sube ni se inserta (root sí)
  protected readonly mant = signal<Mantenimiento>({ activo: false, mensaje: null });
  protected readonly pestana = signal(0);
  protected readonly aviso = signal<{ titulo: string; texto: string } | null>(null);

  /* ---------- Cargas (historial) ---------- */
  protected readonly F = signal<Filtros>({ ...SIN_FILTROS, size: 10 });
  protected readonly historial = signal<Job[]>([]);
  protected readonly total = signal(0);
  protected readonly cargandoHistorial = signal(true);
  protected readonly errorHistorial = signal<string | null>(null);
  protected readonly actualizando = signal(false);
  private qT: ReturnType<typeof setTimeout> | undefined;

  protected readonly paginasTotal = computed(() => Math.max(1, Math.ceil(this.total() / this.F().size)));
  protected readonly listaPaginas = computed(() => paginas(this.F().page, this.paginasTotal()));
  protected readonly rango = computed(() => {
    const f = this.F(), t = this.total();
    return { desde: t ? (f.page - 1) * f.size + 1 : 0, hasta: Math.min(f.page * f.size, t) };
  });
  protected readonly hayFiltros = computed(() => { const f = this.F(); return !!(f.desde || f.hasta || f.q || f.tipo !== 'all' || f.estado !== 'all'); });

  /* ---------- Últimos 7 días (tarjetas del asistente) y conteo del mes del calendario ---------- */
  protected readonly faltantes = signal<Faltantes | null>(null);
  protected readonly conteoMes = signal<number | null>(null);

  protected readonly puedeSubir = computed(() => this.sesion.puedeOperar() && (!this.mant().activo || this.sesion.esRoot()));

  constructor() {
    const t = setInterval(() => void this.cargarMant(), 30000);
    this.carga.entrar();
    inject(DestroyRef).onDestroy(() => { clearInterval(t); clearTimeout(this.qT); this.carga.salir(); });

    // Cuando una carga cambia de estado (terminó, se revisó, se canceló) se recargan la tabla y los faltantes
    effect(() => {
      if (this.carga.cambio() === 0) return;
      untracked(() => { void this.cargarHistorial(); void this.cargarFaltantes(); });
    });
  }

  ngOnInit(): void {
    void this.cargarHistorial();
    void this.cargarFaltantes();
    void this.carga.retomarActivo();
    void this.cargarMant();
  }

  private async cargarMant(): Promise<void> {
    try { this.mant.set(await firstValueFrom(this.http.get<Mantenimiento>(API.mantenimiento))); } catch { /* sigue igual */ }
  }

  /* ---------- Historial ---------- */
  protected async cargarHistorial(): Promise<void> {
    const f = this.F();
    const p = new URLSearchParams({ tipo: f.tipo, estado: f.estado, q: f.q, page: String(f.page), size: String(f.size) });
    if (f.desde) p.set('desde', ISO(f.desde));
    if (f.hasta) p.set('hasta', ISO(f.hasta));
    try {
      const r = await firstValueFrom(this.http.get<Pagina<Recuperacion>>(`${API.historial}?${p}`));
      this.errorHistorial.set(null);
      this.total.set(r.total);
      if (f.page > 1 && !r.items.length && r.total) { this.filtrar({ page: Math.ceil(r.total / f.size) }); return; }
      this.historial.set(r.items.map(aJob));
    } catch (e) {
      this.errorHistorial.set(mensajeError(e));
    } finally {
      this.cargandoHistorial.set(false);
    }
  }

  protected filtrar(cambio: Partial<Filtros>): void {
    this.F.update(f => ({ ...f, page: 1, ...cambio }));
    void this.cargarHistorial();
  }

  // El rango se aplica cuando están las dos fechas (o se borraron las dos)
  protected cambioRango(): void {
    const f = this.F();
    if ((f.desde && f.hasta) || (!f.desde && !f.hasta)) this.filtrar({});
  }

  protected buscar(q: string): void {
    clearTimeout(this.qT);
    this.qT = setTimeout(() => this.filtrar({ q: q.trim() }), 300);
  }

  protected limpiarFiltros(): void { this.F.update(f => ({ ...SIN_FILTROS, size: f.size })); void this.cargarHistorial(); }

  protected async actualizar(): Promise<void> {
    if (this.actualizando()) return;
    this.actualizando.set(true);
    try { await Promise.all([this.cargarHistorial(), this.cargarFaltantes()]); }
    finally { this.actualizando.set(false); }
  }

  // "10 nov 2026" o "10 – 12 nov 2026" según las fechas que trae el archivo
  protected diaReporte(j: Job): string {
    if (!j.fechaMin) return '—';
    const a = fmtDia(j.fechaMin), b = fmtDia(j.fechaMax ?? j.fechaMin);
    if (a === b) return a;
    const [da, ma, aa] = a.split(' '), [, mb, ab] = b.split(' ');
    return ma === mb && aa === ab ? `${da} – ${b}` : `${a} – ${b}`;
  }

  protected lineaFila(j: Job): { texto: string; clase: string } | null {
    if (j.estado === 'ERROR' || j.estado === 'CANCELADO') return { texto: numerosEnTexto(j.mensaje || (j.estado === 'ERROR' ? 'La carga falló.' : 'Carga cancelada.')), clase: j.estado === 'ERROR' ? 'error' : 'aviso' };
    if ((j.estado === 'REVISADO' || j.estado === 'DETENIDO') && puedeInsertar(j)) return { texto: mensajeJob(j).texto, clase: 'proceso' };
    return null;
  }

  protected async verDetalle(j: Job): Promise<void> {
    await this.carga.seguir(j.id);
    setTimeout(() => document.getElementById('carga-activa')?.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  // "Insertar faltantes" de la tabla: abre el detalle y pide la confirmación (antes solo abría el detalle)
  protected async insertarDesdeTabla(j: Job): Promise<void> {
    this.aviso.set(null);
    await this.verDetalle(j);
    const actual = this.carga.job();
    if (actual?.id === j.id && puedeInsertar(actual)) await this.insertar();
  }

  /* ---------- Últimos 7 días para las tarjetas del asistente ---------- */
  protected async cargarFaltantes(): Promise<void> {
    try { this.faltantes.set(await firstValueFrom(this.http.get<Faltantes>(API.faltantes(7)))); }
    catch { /* el asistente funciona sin estos datos (las tarjetas dicen "Sin revisar") */ }
  }

  /* ---------- Asistente ---------- */
  protected abrirAsistente(tipo?: Tipo, dia?: string, resumen?: ResumenDia[]): void {
    if (!this.puedeSubir()) return;
    if (this.carga.subiendo()) {
      this.aviso.set({ titulo: 'Ya se está subiendo un archivo', texto: 'Espera a que termine o cancela esa subida para cargar otro.' });
      return;
    }
    this.aviso.set(null);
    this.carga.errorSubida.set(null);
    const data: DatosAsistente = { dias: this.faltantes()?.dias ?? [], tipo, dia, resumen };
    const ref = this.dialog.open(AsistenteCarga, {
      data, width: '640px', maxWidth: 'calc(100vw - 24px)', maxHeight: 'calc(100vh - 24px)', injector: this.injector, autoFocus: 'first-tabbable',
      ariaLabelledBy: 'asistente-titulo',
    });
    ref.afterClosed().subscribe(() => { void this.cargarHistorial(); void this.cargarFaltantes(); });
  }

  protected volverASubir(j: Job): void {
    this.abrirAsistente(j.tipo, j.fechaMin ? ISO(new Date(j.fechaMin)) : undefined);
  }

  /* ---------- Subida en segundo plano ---------- */
  // Con el asistente abierto el avance se ve ahí; al cerrarlo se ve en la página
  protected readonly pctSubida = computed(() => { const s = this.carga.subida(); return s.total ? Math.min(100, Math.floor(s.hechos * 100 / s.total)) : 0; });

  protected async cancelarSubida(): Promise<void> {
    if (!await confirmar(this.dialog, {
      titulo: '¿Cancelar la subida?', texto: 'El archivo no se guarda. Para recuperarlo habrá que volver a subirlo.',
      ok: 'Sí, cancelar', cancelar: 'No, continuar', peligro: true,
    })) return;
    this.carga.cancelarSubida();
  }

  /* ---------- Carga activa: insertar / detener / cancelar ---------- */
  protected async insertar(): Promise<void> {
    const j = this.carga.job(); if (!j) return;
    const ok = await confirmar(this.dialog, {
      titulo: j.faltaban ? `¿Agregar ${fmt(j.faltaban)} ${palabra(j)}?` : '¿Completar número y texto?',
      texto: j.tipo === 'sms' ? 'Se guardan solo los que faltan y se completa número y texto de los que ya estaban.' : 'Se guardan solo las que faltan. Puede tardar unos minutos.',
      ok: 'Sí, agregar',
    });
    if (!ok) return;
    try { await this.carga.insertar(); }
    catch (e) { this.aviso.set({ titulo: 'No se pudo insertar', texto: mensajeError(e) }); }
  }

  protected async cancelar(): Promise<void> {
    const t = this.carga.textoCancelar();
    if (!await confirmar(this.dialog, { titulo: t.titulo, texto: t.texto, ok: t.ok, cancelar: 'No, continuar', peligro: true })) return;
    try { this.aviso.set(await this.carga.cancelar()); }
    catch (e) { this.aviso.set({ titulo: 'No se pudo cancelar', texto: mensajeError(e) }); }
  }
}
