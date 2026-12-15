import { HttpClient } from '@angular/common/http';
import { Component, computed, DestroyRef, effect, inject, input, OnInit, output, signal, TemplateRef, untracked, viewChild } from '@angular/core';
import { MatDialog, MatDialogRef } from '@angular/material/dialog';
import {
  LucideChevronLeft, LucideChevronRight, LucideMessageSquare, LucidePhone, LucideRefreshCw, LucideUpload, LucideX,
} from '@lucide/angular';
import { firstValueFrom } from 'rxjs';
import { fmt, fmtDiaLargo, fmtDma, fmtFecha, isoLocal, mensajeError, nombreMes } from '../../../core/formato';
import { ResumenDia, ResumenMes, TipoResumen } from '../../../core/modelos';
import { API, CargaService, Tipo } from '../carga.service';
import { Celda, corto, moverMes, resumenDelMes, semanas } from './calendario';

// Pestaña "Días con faltantes": calendario mensual leído de la tabla ResumenDiarioVoices
@Component({
  selector: 'app-dias-mes',
  imports: [LucideChevronLeft, LucideChevronRight, LucidePhone, LucideMessageSquare, LucideRefreshCw, LucideUpload, LucideX],
  templateUrl: './dias-mes.html',
  styleUrl: './dias-mes.scss',
})
export class DiasMes implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly dialog = inject(MatDialog);
  private readonly carga = inject(CargaService);

  readonly puedeOperar = input(false);
  readonly puedeSubir = input(false);
  readonly recuperar = output<{ fecha: string; tipo: Tipo; resumen: ResumenDia[] }>();
  readonly conteo = output<number>();

  protected readonly fmt = fmt;
  protected readonly corto = corto;
  protected readonly fmtDma = fmtDma;
  protected readonly fmtFecha = fmtFecha;
  protected readonly fmtDiaLargo = fmtDiaLargo;
  protected readonly SEMANA = ['Lun', 'Mar', 'Mié', 'Jue', 'Vie', 'Sáb', 'Dom'];
  protected readonly SEMANA_LARGA = ['lunes', 'martes', 'miércoles', 'jueves', 'viernes', 'sábado', 'domingo'];

  private readonly hoyLocal = isoLocal(new Date());
  protected readonly anio = signal(+this.hoyLocal.slice(0, 4));
  protected readonly mes = signal(+this.hoyLocal.slice(5, 7));
  protected readonly tipo = signal<TipoResumen>('Llamadas');
  protected readonly datos = signal<ResumenMes | null>(null);
  protected readonly cargando = signal(true);
  protected readonly error = signal<string | null>(null);

  // La API dice qué día es hoy en México (por si el equipo tiene otra hora)
  protected readonly hoy = computed(() => this.datos()?.hoy ?? this.hoyLocal);
  protected readonly titulo = computed(() => nombreMes(this.anio(), this.mes()));
  protected readonly anterior = computed(() => moverMes(this.anio(), this.mes(), -1, this.hoy()));
  protected readonly siguiente = computed(() => moverMes(this.anio(), this.mes(), 1, this.hoy()));
  protected readonly celdas = computed(() => semanas(this.anio(), this.mes(), this.hoy(), this.datos()?.dias ?? []));
  protected readonly resumen = computed(() => resumenDelMes(this.celdas()));

  /* ---------- Panel lateral del día ---------- */
  private readonly panelTpl = viewChild.required<TemplateRef<unknown>>('panel');
  private panelRef: MatDialogRef<unknown> | null = null;
  protected readonly sel = signal<Celda | null>(null);
  protected readonly recalculando = signal(false);
  protected readonly errorPanel = signal<string | null>(null);
  protected readonly okPanel = signal<string | null>(null);
  protected readonly puedeRecalcular = computed(() => {
    const c = this.sel(), d = this.datos();
    return !!c && !!d && this.puedeOperar() && c.fecha < this.hoy() && c.fecha >= d.historiaDesde;
  });

  private pedido = 0;

  constructor() {
    // Al terminar una carga la API recalcula sus días: se vuelve a leer el mes (con un respiro para que termine)
    let t: ReturnType<typeof setTimeout> | undefined;
    effect(() => {
      if (this.carga.cambio() === 0) return;
      untracked(() => { clearTimeout(t); t = setTimeout(() => void this.cargar(), 4000); });
    });
    effect(() => { const d = this.datos(); if (d) untracked(() => this.conteo.emit(this.resumen().diasConFaltantes)); });
    inject(DestroyRef).onDestroy(() => { clearTimeout(t); this.panelRef?.close(); });
  }

  ngOnInit(): void { void this.cargar(); }

  protected async cargar(): Promise<void> {
    const n = ++this.pedido;
    this.cargando.set(true);
    try {
      const r = await firstValueFrom(this.http.get<ResumenMes>(API.resumenMes(this.anio(), this.mes(), this.tipo())));
      if (n !== this.pedido) return;   // ya se pidió otro mes
      this.datos.set(r);
      this.error.set(null);
      this.refrescarSel();
    } catch (e) {
      if (n === this.pedido) this.error.set(mensajeError(e));
    } finally {
      if (n === this.pedido) this.cargando.set(false);
    }
  }

  protected irA(m: { anio: number; mes: number } | null): void {
    if (!m) return;
    this.anio.set(m.anio); this.mes.set(m.mes);
    void this.cargar();
  }

  protected irAHoy(): void { this.irA({ anio: +this.hoy().slice(0, 4), mes: +this.hoy().slice(5, 7) }); }

  protected elegirTipo(t: TipoResumen): void {
    if (this.tipo() === t) return;
    this.tipo.set(t);
    void this.cargar();
  }

  protected etiqueta(c: Celda): string {
    return `${fmtDiaLargo(c.fecha)}: ${c.texto}`;
  }

  /* ---------- Panel ---------- */
  protected abrir(c: Celda): void {
    if (c.estado === 'futuro' || c.estado === 'hoy') return;
    this.sel.set(c);
    this.errorPanel.set(null); this.okPanel.set(null);
    if (this.panelRef) return;
    this.panelRef = this.dialog.open(this.panelTpl(), {
      panelClass: 'cajon', position: { right: '0', top: '0' }, height: '100%', width: '400px', maxWidth: '100vw',
      ariaLabelledBy: 'dia-titulo', autoFocus: 'dialog',
    });
    this.panelRef.afterClosed().subscribe(() => { this.panelRef = null; this.sel.set(null); });
  }

  protected cerrarPanel(): void { this.panelRef?.close(); }

  // Después de recargar, el panel muestra los datos nuevos del mismo día
  private refrescarSel(): void {
    const s = this.sel(); if (!s) return;
    const nueva = this.celdas().flat().find(c => c?.fecha === s.fecha);
    if (nueva) this.sel.set(nueva);
  }

  protected async recalcular(): Promise<void> {
    const c = this.sel(); if (!c || this.recalculando()) return;
    this.recalculando.set(true);
    this.errorPanel.set(null); this.okPanel.set(null);
    try {
      await firstValueFrom(this.http.post(API.recalcular, { fecha: c.fecha, tipo: this.tipo() }));
      await this.cargar();
      this.okPanel.set('Listo: se recalculó con lo que hay guardado ahorita.');
    } catch (e) {
      this.errorPanel.set(mensajeError(e));
    } finally {
      this.recalculando.set(false);
    }
  }

  protected irARecuperar(): void {
    const c = this.sel(); if (!c) return;
    const tipo: Tipo = this.tipo() === 'SMS' ? 'sms' : 'blaster';
    this.panelRef?.close();
    this.recuperar.emit({ fecha: c.fecha, tipo, resumen: this.datos()?.dias ?? [] });
  }
}
