import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { MatCalendarCellClassFunction, MatDatepickerModule } from '@angular/material/datepicker';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MAT_DIALOG_DATA, MatDialog, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatStepper, MatStepperModule } from '@angular/material/stepper';
import {
  LucideCalendarDays, LucideCheck, LucideCircleCheck, LucideCircleExclamationPoint, LucideFileUp, LucideMessageSquare, LucidePhone, LucideX,
} from '@lucide/angular';
import { confirmar } from '../../../compartido/confirmar';
import { diaSemana, fmt, fmtDia, fmtDma, fmtPeso, isoLocal, mensajeError, plural } from '../../../core/formato';
import { DiaFaltantes, ResumenDia } from '../../../core/modelos';
import {
  bloques, CargaService, enInsercion, insertadasTexto, mensajeJob, palabra, pctJob, textoInsertar, TIPO, Tipo,
} from '../carga.service';
import {
  canalDe, coincidenFechas, diasDelRango, MAX_BYTES, MAX_DIAS_RANGO, pasoCompleto, Rango, tarjetaDia, textoRango, ultimos7, validarArchivo, validarRango,
} from './reglas';

export interface DatosAsistente {
  dias: DiaFaltantes[];        // lo que dio /api/reportes/faltantes (puede venir vacío si falló)
  tipo?: Tipo;
  dia?: string;                // AAAA-MM-DD ya elegido (desde "Días con faltantes" o "Volver a subir")
  resumen?: ResumenDia[];      // resumen del mes que se veía en el calendario (para marcar días con faltantes)
}

type Fase = 'datos' | 'subiendo' | 'proceso' | 'error';

// Asistente de 4 pasos para cargar un reporte de Voices: tipo → día → archivo → confirmar (y avance hasta el resultado)
@Component({
  selector: 'app-asistente-carga',
  imports: [
    MatDialogModule, MatStepperModule, MatDatepickerModule, MatFormFieldModule, MatInputModule,
    LucideCheck, LucidePhone, LucideMessageSquare, LucideFileUp, LucideX, LucideCircleCheck, LucideCircleExclamationPoint, LucideCalendarDays,
  ],
  templateUrl: './asistente-carga.html',
  styleUrl: './asistente-carga.scss',
})
export class AsistenteCarga {
  private readonly datos = inject<DatosAsistente>(MAT_DIALOG_DATA);
  private readonly ref = inject(MatDialogRef<AsistenteCarga>);
  private readonly dialog = inject(MatDialog);
  protected readonly carga = inject(CargaService);

  protected readonly fmt = fmt;
  protected readonly plural = plural;
  protected readonly fmtDia = fmtDia;
  protected readonly fmtPeso = fmtPeso;
  protected readonly diaSemana = diaSemana;
  protected readonly TIPO = TIPO;
  protected readonly maxGb = MAX_BYTES / 1024 ** 3;
  protected readonly fmtDma = fmtDma;
  protected readonly textoRango = textoRango;
  protected readonly MAX_DIAS_RANGO = MAX_DIAS_RANGO;

  protected readonly dias = ultimos7(this.datos.dias);
  readonly tipo = signal<Tipo | null>(this.datos.tipo ?? null);
  readonly dia = signal<string | null>(null);
  readonly archivo = signal<File | null>(null);
  protected readonly errorArchivo = signal<string | null>(null);
  protected readonly sobre = signal(false);

  protected readonly fase = signal<Fase>('datos');
  protected readonly error = signal<string | null>(null);
  private jobId: string | null = null;
  private cerrado = false;   // se cerró y la subida sigue en segundo plano

  /* ---------- "Elegir otra fecha": un día o un rango de hasta 7 días ---------- */
  protected readonly otra = signal(false);
  protected readonly modo = signal<'dia' | 'rango'>('dia');
  readonly rango = signal<Rango | null>(null);
  protected readonly ayer = new Date(new Date().getFullYear(), new Date().getMonth(), new Date().getDate() - 1);
  // Resumen ya leído de la API (meses leídos por clave "tipo|AAAA-M")
  private readonly resumen = signal<ResumenDia[]>(this.datos.resumen ?? []);
  private readonly mesesLeidos = new Set<string>();
  protected readonly errorRango = computed(() => {
    const r = this.rango();
    return r?.desde && r.hasta ? validarRango(r) : null;
  });
  private readonly conFaltantes = computed(() => {
    const tipo = this.tipo() === 'sms' ? 'SMS' : 'Llamadas';
    return new Set(this.resumen().filter(r => r.tipo === tipo && (r.faltantes > 0 || r.faltantesEsEstimado)).map(r => r.fecha));
  });
  // Amarillo = días con faltantes del tipo elegido
  protected readonly claseFecha: MatCalendarCellClassFunction<Date> = (d, vista) =>
    vista === 'month' && this.conFaltantes().has(isoLocal(d)) ? 'dia-faltan' : '';
  // Las fechas que se eligieron (tarjeta o calendario), para validar el archivo
  readonly fechasElegidas = computed<Rango | null>(() => this.rango() ?? (this.dia() ? { desde: this.dia()!, hasta: this.dia()! } : null));

  private readonly sel = computed(() => ({ tipo: this.tipo(), dia: this.dia(), archivo: this.archivo(), rango: this.rango() }));
  readonly paso1 = computed(() => pasoCompleto(0, this.sel(), this.dias));
  readonly paso2 = computed(() => pasoCompleto(1, this.sel(), this.dias));
  readonly paso3 = computed(() => pasoCompleto(2, this.sel(), this.dias));

  protected readonly tarjetas = computed(() => this.dias.map(d => tarjetaDia(d, this.tipo())));
  protected readonly canal = computed(() => canalDe(this.dias.find(d => d.fecha === this.dia()), this.tipo()));
  protected readonly palabraTipo = computed(() => (this.tipo() === 'sms' ? 'mensajes' : 'llamadas'));

  // La carga que se subió desde este asistente
  protected readonly job = computed(() => { const j = this.carga.job(); return j && j.id === this.jobId ? j : null; });
  protected readonly etapa = computed(() => {
    const j = this.job();
    if (!j) return 'revisando';
    if (j.estado === 'SUBIDO' || j.estado === 'LEYENDO') return 'revisando';
    if (j.estado === 'REVISADO' || j.estado === 'DETENIDO') return 'revisado';
    if (enInsercion(j)) return 'insertando';
    if (j.estado === 'TERMINADO') return 'terminado';
    return 'fallo';   // ERROR / CANCELADO
  });
  // ¿El archivo revisado trae las fechas elegidas? 'no' = no se deja insertar
  protected readonly coincide = computed(() => { const j = this.job(); return j ? coincidenFechas(j.fechaMin, j.fechaMax, this.fechasElegidas()) : null; });
  protected readonly pctSubida = computed(() => { const s = this.carga.subida(); return s.total ? Math.min(100, Math.floor(s.hechos * 100 / s.total)) : 0; });

  protected readonly mensajeJob = mensajeJob;
  protected readonly pctJob = pctJob;
  protected readonly bloques = bloques;
  protected readonly textoInsertar = textoInsertar;
  protected readonly insertadasTexto = insertadasTexto;

  constructor() {
    // Día que ya venía elegido: solo si se puede usar
    const d = this.datos.dia;
    if (d && this.dias.some(x => x.fecha === d)) this.dia.set(d);
    else if (d && d < isoLocal(new Date())) {
      // Un día fuera de los últimos 7 (desde el calendario): se abre "Elegir otra fecha" con ese día
      this.otra.set(true);
      this.rango.set({ desde: d, hasta: d });
      void this.leerResumen(new Date(d + 'T00:00:00'));
    }
    inject(DestroyRef).onDestroy(() => { this.cerrado = true; });
    this.ref.disableClose = true;   // se cierra con los botones (no perder una subida por un clic fuera)
  }

  protected elegirTipo(t: Tipo, stepper?: MatStepper): void {
    const cambio = this.tipo() !== t;
    this.tipo.set(t);
    // si el día elegido no sirve para este tipo, se quita
    if (this.dia() && !this.paso2()) this.dia.set(null);
    if (cambio && this.otra()) void this.leerResumen();
    if (stepper) setTimeout(() => stepper.next());
  }

  protected elegirDia(fecha: string): void {
    const t = this.tarjetas().find(x => x.fecha === fecha);
    if (t?.elegible) { this.dia.set(fecha); this.rango.set(null); }
  }

  protected abrirOtra(): void {
    this.otra.set(true);
    void this.leerResumen();
  }

  protected cerrarOtra(): void { this.otra.set(false); this.rango.set(null); }

  protected cambiarModo(m: 'dia' | 'rango'): void {
    if (this.modo() === m) return;
    this.modo.set(m);
    this.rango.set(null);
  }

  protected fechaUnica(d: Date | null): void {
    this.dia.set(null);
    this.rango.set(d ? { desde: isoLocal(d), hasta: isoLocal(d) } : null);
  }

  // Se llaman al escribir y al elegir en el calendario: si la fecha no cambió no se toca nada
  protected inicioRango(d: Date | null): void {
    if (!d) return;
    const desde = isoLocal(d), r = this.rango();
    if (r?.desde === desde) return;
    this.dia.set(null);
    this.rango.set({ desde, hasta: r?.hasta && r.hasta >= desde ? r.hasta : '' });
  }

  protected finRango(d: Date | null): void {
    const r = this.rango();
    if (!r || !d || r.hasta === isoLocal(d)) return;
    this.rango.set({ desde: r.desde, hasta: isoLocal(d) });
  }

  protected fechaDe(iso: string | undefined): Date | null { return iso ? new Date(iso + 'T00:00:00') : null; }

  // Lee el resumen del mes de la fecha (y los 3 anteriores) para marcar los días con faltantes en el calendario
  private async leerResumen(base: Date = new Date()): Promise<void> {
    const t = this.tipo(); if (!t) return;
    const pedidos: Promise<void>[] = [];
    for (let i = 0; i < 4; i++) {
      const f = new Date(base.getFullYear(), base.getMonth() - i, 1);
      const clave = `${t}|${f.getFullYear()}-${f.getMonth() + 1}`;
      if (this.mesesLeidos.has(clave) || f > new Date()) continue;
      this.mesesLeidos.add(clave);
      pedidos.push(this.carga.resumenMes(f.getFullYear(), f.getMonth() + 1, t)
        .then(r => this.resumen.update(a => [...new Map([...a, ...r.dias].map(x => [`${x.tipo}|${x.fecha}`, x] as const)).values()]))
        .catch(() => { this.mesesLeidos.delete(clave); }));
    }
    await Promise.all(pedidos);
  }

  // Flechas del teclado entre las tarjetas de días (grupo de radio)
  protected teclaDia(e: KeyboardEvent): void {
    const dir = e.key === 'ArrowRight' || e.key === 'ArrowDown' ? 1 : e.key === 'ArrowLeft' || e.key === 'ArrowUp' ? -1 : 0;
    if (!dir) return;
    e.preventDefault();
    const botones = Array.from((e.currentTarget as HTMLElement).parentElement!.querySelectorAll<HTMLButtonElement>('button:not([disabled])'));
    const actual = botones.indexOf(e.currentTarget as HTMLButtonElement);
    const sig = botones[(actual + dir + botones.length) % botones.length];
    sig?.focus(); sig?.click();
  }

  protected tomarArchivo(f: File | null | undefined): void {
    if (!f) return;
    this.archivo.set(f);
    this.errorArchivo.set(validarArchivo(f));
  }

  protected elegirArchivo(e: Event): void {
    const input = e.target as HTMLInputElement;
    this.tomarArchivo(input.files?.[0]);
    input.value = '';
  }

  protected soltar(e: DragEvent): void {
    e.preventDefault(); this.sobre.set(false);
    this.tomarArchivo(e.dataTransfer?.files?.[0]);
  }

  protected arrastrando(e: DragEvent, v: boolean): void { e.preventDefault(); this.sobre.set(v); }

  protected quitarArchivo(): void { this.archivo.set(null); this.errorArchivo.set(null); }

  protected estimado(): string {
    const r = this.rango();
    if (r && !this.dia()) {
      const tipo = this.tipo() === 'sms' ? 'SMS' : 'Llamadas';
      const dias = this.resumen().filter(x => x.tipo === tipo && x.fecha >= r.desde && x.fecha <= r.hasta);
      if (!dias.length) return 'Sin dato (se sabrá al revisar el archivo)';
      const total = dias.reduce((s, x) => s + x.faltantes, 0), est = dias.some(x => x.faltantesEsEstimado && x.faltantes > 0),
        est0 = dias.some(x => x.faltantesEsEstimado && !x.faltantes);   // días sin datos
      if (!total && est0) return 'Sin dato (se sabrá al revisar el archivo)';
      if (!total) return dias.length === diasDelRango(r) ? 'Ninguno: completo' : 'Sin dato de algunos días (se sabrá al revisar el archivo)';
      return `${est ? '~' : ''}${plural(total, this.tipo() === 'sms' ? 'mensaje' : 'llamada', this.palabraTipo())}${est ? ' (estimado)' : ''}`;
    }
    const c = this.canal();
    if (!c || c.estado === 'SIN_DATOS') return 'Sin dato (se sabrá al revisar el archivo)';
    if (c.estado === 'COMPLETO') return 'Ninguno: el día está completo';
    return `${c.faltanEsEstimado ? '~' : ''}${plural(c.faltan, this.tipo() === 'sms' ? 'mensaje' : 'llamada', this.palabraTipo())}${c.faltanEsEstimado ? ' (estimado)' : ''}`;
  }

  /* ---------- Subir y recuperar ---------- */
  async subir(): Promise<void> {
    const f = this.archivo(), t = this.tipo();
    if (!f || !t || !this.paso1() || !this.paso2() || !this.paso3() || this.fase() !== 'datos') return;
    this.fase.set('subiendo');
    this.error.set(null);
    try {
      this.jobId = await this.carga.subir(f, t);
      this.fase.set('proceso');
    } catch (e) {
      this.error.set(mensajeError(e));
      this.fase.set('error');
      if (!this.cerrado) this.carga.errorSubida.set(null);   // el error ya se ve aquí
    }
  }

  protected cancelarSubida(): void { this.carga.cancelarSubida(); }

  protected async insertar(): Promise<void> {
    const j = this.job(); if (!j) return;
    const ok = await confirmar(this.dialog, {
      titulo: j.faltaban ? `¿Agregar ${fmt(j.faltaban)} ${palabra(j)}?` : '¿Completar número y texto?',
      texto: j.tipo === 'sms' ? 'Se guardan solo los que faltan y se completa número y texto de los que ya estaban.' : 'Se guardan solo las que faltan. Puede tardar unos minutos.',
      ok: 'Sí, agregar',
    });
    if (!ok) return;
    try { await this.carga.insertar(); }
    catch (e) { this.error.set(mensajeError(e)); }
  }

  protected async detener(): Promise<void> {
    const t = this.carga.textoCancelar();
    if (!await confirmar(this.dialog, { titulo: t.titulo, texto: t.texto, ok: t.ok, cancelar: 'No, continuar', peligro: true })) return;
    try { await this.carga.cancelar(); }
    catch (e) { this.error.set(mensajeError(e)); }
  }

  // El título ya dice cuántas faltan: aquí solo el resto del mensaje
  protected detalle(j: NonNullable<ReturnType<typeof this.job>>): string {
    const t = mensajeJob(j).texto;
    const i = t.indexOf('. ');
    return t.startsWith('Faltan ') && i > 0 ? t.slice(i + 2) : t;
  }

  protected reintentar(): void { this.fase.set('datos'); this.error.set(null); }

  protected cerrar(): void { this.ref.close(this.jobId); }
}
