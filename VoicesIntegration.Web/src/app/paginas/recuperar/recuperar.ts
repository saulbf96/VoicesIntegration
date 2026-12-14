import { HttpClient, HttpEventType } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom, Subscription } from 'rxjs';
import { EstadoService } from '../../core/estado.service';
import { ayerLocal, fmt, fmtFecha, hoyLocal, mensajeError, nombreCorto, paginas } from '../../core/formato';
import { Huecos, Mantenimiento, Pagina, Recuperacion } from '../../core/modelos';
import { SesionService } from '../../core/sesion.service';

const API = {
  lista: '/api/recuperacion/',
  historial: '/api/recuperacion/historial',
  job: (id: string) => `/api/recuperacion/${id}`,
  insertar: (id: string) => `/api/recuperacion/${id}/insertar`,
  cancelar: (id: string) => `/api/recuperacion/${id}/cancelar`,
  mantenimiento: '/api/recuperacion/mantenimiento',
  huecos: '/api/reportes/huecos',
};
const POLL_MS = 3000;
const ACTIVOS = ['SUBIDO', 'LEYENDO', 'POR_INSERTAR', 'INSERTANDO'];
const TIPO: Record<string, string> = { blaster: 'Llamadas', sms: 'SMS' };
const ST: Record<string, [string, string]> = {
  TERMINADO: ['ok', 'TERMINADO'], INSERTANDO: ['run', 'INSERTANDO'], ERROR: ['err', 'ERROR'], CANCELADO: ['err', 'CANCELADO'],
  DETENIDO: ['run', 'DETENIDO'], POR_INSERTAR: ['run', 'POR INSERTAR'], REVISADO: ['run', 'REVISADO'], LEYENDO: ['run', 'LEYENDO'], SUBIDO: ['run', 'SUBIDO'],
};

// Lo mismo que manda la API, con nombres cortos para la pantalla
interface Job {
  id: string; subido: string; tipo: 'blaster' | 'sms'; archivo: string; estado: string; usuario: string | null;
  leidas: number; faltaban: number | null; insertadas: number | null; mensaje: string | null;
  fechaMin: string | null; fechaMax: string | null; yaExistian: number | null; sinMarcar: number | null;
  aNum: number | null; omitidas: number | null; corte: string | null;
}
const aJob = (j: Recuperacion): Job => ({
  id: j.jobId, subido: j.fechaSubida, tipo: (j.canal || 'BLASTER').toLowerCase() as Job['tipo'], archivo: j.archivo || '',
  estado: j.estado, usuario: j.usuario, leidas: j.filasLeidas, faltaban: j.faltantes, insertadas: j.insertadas, mensaje: j.mensaje,
  fechaMin: j.desde, fechaMax: j.hasta, yaExistian: j.yaExistian, sinMarcar: j.filasSinMarcar, aNum: j.aNumActualizados,
  omitidas: j.omitidas, corte: j.corte,
});

type Paso = 'running' | 'confirm' | 'insert' | 'cancelled' | null;
interface Mensaje { texto: string; clase: string }
interface ResultadoDia { titulo: Mensaje; detalle: { texto: string; mal: boolean }[]; hora: string }

@Component({
  selector: 'app-recuperar',
  imports: [FormsModule],
  templateUrl: './recuperar.html',
  styleUrl: './recuperar.css',
})
export class RecuperarPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly estado = inject(EstadoService);
  protected readonly sesion = inject(SesionService);

  protected readonly fmt = fmt;
  protected readonly fmtFecha = fmtFecha;
  protected readonly nombreCorto = nombreCorto;
  protected readonly TIPO = TIPO;
  protected readonly ayer = ayerLocal;
  protected readonly hoy = hoyLocal;

  // Mantenimiento: no se sube ni se inserta
  protected readonly mant = signal<Mantenimiento>({ activo: false, mensaje: null });

  // 1) Revisar día
  protected dia = ayerLocal();
  protected readonly revisando = signal(false);
  protected readonly resultadoDia = signal<ResultadoDia | null>(null);

  // 2) Subir
  protected readonly tipoUpload = signal<'blaster' | 'sms'>('blaster');
  protected readonly archivo = signal<File | null>(null);
  protected readonly sobre = signal(false);
  protected readonly msgSubida = signal<Mensaje | null>(null);
  private subida: Subscription | null = null;
  protected readonly subiendo = signal(false);

  // Trabajo activo + diálogo
  protected readonly job = signal<Job | null>(null);
  protected readonly paso = signal<Paso>(null);
  protected readonly dlg = signal({ titulo: '', hechos: 0, total: 0, unidad: '', archivo: '' });
  protected readonly cancelTitulo = signal('');
  protected readonly cancelTexto = signal('');
  protected readonly cancelOk = signal('');
  protected readonly cancelMsg = signal('');
  protected readonly cancelTituloFin = signal('Carga cancelada');
  private cancelPedido = false;
  private pollT: ReturnType<typeof setTimeout> | undefined;

  // Historial
  protected readonly F = signal({ dia: '', tipo: 'all', estado: 'all', q: '', page: 1, size: 10 });
  protected readonly historial = signal<Job[]>([]);
  protected readonly total = signal(0);
  protected readonly errorHistorial = signal<string | null>(null);
  protected readonly actualizando = signal(false);
  protected readonly actualizadoA = signal('');
  private qT: ReturnType<typeof setTimeout> | undefined;

  protected readonly paginasTotal = computed(() => Math.max(1, Math.ceil(this.total() / this.F().size)));
  protected readonly listaPaginas = computed(() => paginas(this.F().page, this.paginasTotal()));
  protected readonly rango = computed(() => {
    const f = this.F(), t = this.total();
    return { desde: t ? (f.page - 1) * f.size + 1 : 0, hasta: Math.min(f.page * f.size, t) };
  });

  protected readonly pctDlg = computed(() => { const d = this.dlg(); return d.total ? Math.min(100, Math.floor(d.hechos * 100 / d.total)) : 0; });

  constructor() {
    const t1 = setInterval(() => void this.cargarMant(), 30000);
    inject(DestroyRef).onDestroy(() => { clearInterval(t1); clearTimeout(this.pollT); clearTimeout(this.qT); this.subida?.unsubscribe(); });
  }

  ngOnInit(): void {
    void this.cargarHistorial();
    void this.retomarActivo();
    void this.cargarMant();
  }

  /* ---------- Mantenimiento ---------- */
  private async cargarMant(): Promise<void> {
    try { this.mant.set(await firstValueFrom(this.http.get<Mantenimiento>(API.mantenimiento))); } catch { /* sigue igual */ }
  }

  /* ---------- Historial ---------- */
  protected st(estado: string): [string, string] { return ST[estado] ?? ['run', estado]; }

  protected async cargarHistorial(): Promise<void> {
    const f = this.F();
    const p = new URLSearchParams({ dia: f.dia, tipo: f.tipo, estado: f.estado, q: f.q, page: String(f.page), size: String(f.size) });
    try {
      const r = await firstValueFrom(this.http.get<Pagina<Recuperacion>>(`${API.historial}?${p}`));
      this.errorHistorial.set(null);
      this.total.set(r.total);
      if (f.page > 1 && !r.items.length && r.total) { this.filtrar({ page: Math.ceil(r.total / f.size) }); return; }
      this.historial.set(r.items.map(aJob));
    } catch (e) {
      this.errorHistorial.set(mensajeError(e));
    }
  }

  protected filtrar(cambio: Partial<ReturnType<typeof this.F>>): void {
    this.F.update(f => ({ ...f, page: 1, ...cambio }));
    void this.cargarHistorial();
  }

  protected buscar(q: string): void {
    clearTimeout(this.qT);
    this.qT = setTimeout(() => this.filtrar({ q: q.trim() }), 300);
  }

  protected limpiarFiltros(): void { this.F.set({ dia: '', tipo: 'all', estado: 'all', q: '', page: 1, size: this.F().size }); void this.cargarHistorial(); }

  protected async actualizar(): Promise<void> {
    if (this.actualizando()) return;
    this.actualizando.set(true);
    try { await Promise.all([this.cargarHistorial(), this.estado.cargar().catch(() => undefined)]); }
    finally {
      this.actualizando.set(false);
      this.actualizadoA.set(new Date().toLocaleTimeString('es-MX', { hour12: false }));
    }
  }

  protected puedeInsertarFila(r: Job): boolean {
    return (r.estado === 'REVISADO' || r.estado === 'DETENIDO') && ((r.faltaban ?? 0) > 0 || r.tipo === 'sms');
  }

  protected verDetalle(r: Job): void {
    void this.seguir(r.id, false);
    document.getElementById('job-card')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  /* ---------- 1) Revisar día ---------- */
  protected async revisarDia(): Promise<void> {
    if (this.revisando()) return;
    const fecha = this.dia;
    const hora = () => new Date().toLocaleTimeString('es-MX', { hour12: false });
    if (!fecha) { this.resultadoDia.set({ titulo: { texto: 'Elige un día.', clase: 'err' }, detalle: [], hora: '' }); return; }
    if (fecha > ayerLocal()) {
      this.resultadoDia.set({ titulo: { texto: 'Solo se pueden revisar días que ya terminaron (hasta ayer).', clase: 'err' }, detalle: [], hora: '' });
      return;
    }
    this.revisando.set(true);
    this.resultadoDia.set({ titulo: { texto: 'Revisando el día, espera un momento...', clase: 'muted' }, detalle: [], hora: '' });
    try {
      this.resultadoDia.set({ ...(await this.calcularDia(fecha)), hora: hora() });
    } catch (e) {
      this.resultadoDia.set({ titulo: { texto: mensajeError(e), clase: 'err' }, detalle: [], hora: hora() });
    } finally {
      this.revisando.set(false);
    }
  }

  private async calcularDia(fecha: string): Promise<Omit<ResultadoDia, 'hora'>> {
    const r = await firstValueFrom(this.http.get<Huecos>(`${API.huecos}?fecha=${fecha}`));
    const recs = await firstValueFrom(this.http.get<Recuperacion[]>(API.lista)).catch(() => [] as Recuperacion[]);
    const salud = await this.estado.cargar().catch(() => null);
    const bandeja = (salud?.revisiones?.['inbox']?.datos ?? {}) as Record<string, unknown>;
    const pendientes = Number(bandeja['pendientes'] ?? 0);
    const masViejo = bandeja['pendiente_mas_viejo_utc'] ? new Date(String(bandeja['pendiente_mas_viejo_utc'])) : null;
    const dia = fecha.split('-').reverse().join('/');

    if (pendientes > 0 && (!masViejo || masViejo <= new Date(fecha + 'T23:59:59')))
      return { titulo: { texto: `Aún hay ${fmt(pendientes)} avisos en la bandeja. Revisa cuando esté en 0.`, clase: 'warn' }, detalle: [] };

    const [hi, mi] = (r.horarioInicio || '07:00').split(':').map(Number), [hf, mf] = (r.horarioFin || '22:00').split(':').map(Number);
    const UMBRAL = 50;
    const cortes = r.ventanasSinServicio.map(v => {
      const d = new Date(v.desde), h = new Date(v.hasta);
      const ini = new Date(d); ini.setHours(hi, mi, 0, 0);
      const fin = new Date(d); fin.setHours(hf, mf, 0, 0);
      const a = d < ini ? ini : d, b = h > fin ? fin : h;
      return { a, b, min: Math.round((+b - +a) / 60000), bl: (v.avisos_Blaster_Cerca || 0) >= UMBRAL, sms: (v.avisos_Sms_Cerca || 0) >= UMBRAL };
    }).filter(c => c.min >= 1 && (c.bl || c.sms));

    const hhmm = (x: Date) => x.toLocaleTimeString('es-MX', { hour: '2-digit', minute: '2-digit', hour12: false });
    const diaLocal = (x: string | Date) => { const d = new Date(x); d.setHours(0, 0, 0, 0); return d.getTime(); };
    const cubre = (j: Recuperacion, c: { a: Date }) => !!j.desde && !!j.hasta && diaLocal(j.desde) <= diaLocal(c.a) && diaLocal(c.a) <= diaLocal(j.hasta);
    const estado = (c: { a: Date }, canal: string) => {
      const js = recs.filter(j => (j.canal || 'BLASTER') === canal && cubre(j, c));
      if (js.some(j => j.estado === 'TERMINADO' || (j.estado === 'REVISADO' && j.faltantes === 0))) return 'OK';
      if (js.some(j => (j.estado === 'REVISADO' || j.estado === 'DETENIDO') && (j.faltantes ?? 0) > 0)) return 'INSERTAR';
      if (js.some(j => ['POR_INSERTAR', 'INSERTANDO'].includes(j.estado))) return 'CURSO';
      return 'FALTA';
    };
    const canales = (c: (typeof cortes)[number]) => ([c.bl && ['BLASTER', 'Llamadas'], c.sms && ['SMS', 'SMS']].filter(Boolean) as string[][])
      .map(([canal, nombre]) => ({ nombre, est: estado(c, canal) }));
    const todos = cortes.flatMap(canales);

    if (!todos.length || todos.every(x => x.est === 'OK'))
      return { titulo: { texto: todos.length ? `${dia}: todo OK (lo que faltaba ya se recuperó).` : `${dia}: todo OK, no falta nada.`, clase: 'ok' }, detalle: [] };

    const faltan = [...new Set(todos.filter(x => x.est === 'FALTA').map(x => x.nombre))];
    const titulo = faltan.length ? { texto: `${dia}: faltan datos. Sube el reporte del día de: ${faltan.join(' y ')}.`, clase: 'err' }
      : todos.some(x => x.est === 'INSERTAR') ? { texto: `${dia}: falta dar "Insertar faltantes" en el historial.`, clase: 'warn' }
        : { texto: `${dia}: recuperando, espera a que termine.`, clase: 'warn' };
    const texto: Record<string, string> = { OK: 'recuperado', INSERTAR: 'falta insertar', CURSO: 'recuperando', FALTA: 'falta' };
    const detalle = cortes.map(c => {
      const cs = canales(c).filter(x => x.est !== 'OK');
      return cs.length ? { texto: `${hhmm(c.a)} a ${hhmm(c.b)} (${c.min} min): ` + cs.map(x => `${x.nombre}: ${texto[x.est]}`).join(', '), mal: cs.some(x => x.est === 'FALTA') } : null;
    }).filter((x): x is { texto: string; mal: boolean } => !!x);
    return { titulo, detalle };
  }

  /* ---------- 2) Subir ---------- */
  protected elegir(e: Event): void {
    const f = (e.target as HTMLInputElement).files?.[0] ?? null;
    this.archivo.set(f); this.msgSubida.set(null);
  }

  protected soltar(e: DragEvent): void {
    e.preventDefault(); this.sobre.set(false);
    const f = e.dataTransfer?.files?.[0];
    if (f) { this.archivo.set(f); this.msgSubida.set(null); }
  }

  protected arrastrando(e: DragEvent, v: boolean): void { e.preventDefault(); this.sobre.set(v); }

  protected subir(input: HTMLInputElement): void {
    const f = this.archivo();
    if (this.mant().activo) { this.msgSubida.set({ texto: this.mant().mensaje ?? 'Recuperación en mantenimiento.', clase: 'warn' }); return; }
    if (!f) { input.click(); return; }
    if (!/\.(csv|zip)$/i.test(f.name)) { this.msgSubida.set({ texto: 'Solo se aceptan .csv o .zip.', clase: 'err' }); return; }

    const fd = new FormData();
    fd.append('canal', this.tipoUpload().toUpperCase());
    fd.append('archivo', f, f.name);
    this.subiendo.set(true);
    this.dlg.set({ titulo: 'Subiendo archivo', hechos: 0, total: f.size / 1048576, unidad: ' MB', archivo: `${TIPO[this.tipoUpload()]} · ${f.name}` });
    this.paso.set('running');

    this.subida = this.http.post<{ jobId: string }>(API.lista, fd, { reportProgress: true, observe: 'events' }).subscribe({
      next: ev => {
        if (ev.type === HttpEventType.UploadProgress && ev.total)
          this.dlg.update(d => ({ ...d, hechos: ev.loaded / 1048576, total: ev.total! / 1048576 }));
        if (ev.type === HttpEventType.Response) {
          this.subida = null; this.subiendo.set(false);
          this.msgSubida.set({ texto: 'Archivo recibido. Revisando en el servidor (puede tardar unos minutos)...', clase: 'ok' });
          this.archivo.set(null); input.value = '';
          void this.seguir(ev.body!.jobId, true);
          void this.cargarHistorial();
        }
      },
      error: e => {
        this.subida = null; this.subiendo.set(false); this.paso.set(null);
        this.msgSubida.set({ texto: mensajeError(e), clase: 'err' });
      },
    });
  }

  /* ---------- Trabajo activo ---------- */
  protected readonly enInsercion = (j: Job | null) => !!j && (j.estado === 'POR_INSERTAR' || j.estado === 'INSERTANDO');
  protected puedeInsertar(j: Job): boolean {
    return (j.estado === 'REVISADO' || j.estado === 'DETENIDO' || (j.estado === 'ERROR' && j.faltaban != null)) && ((j.faltaban ?? 0) > 0 || j.tipo === 'sms');
  }
  protected palabra(j: Job): string { return j.tipo === 'sms' ? 'mensajes' : 'llamadas'; }

  // SMS sin faltantes: el SP avisa "Bloque X de Y" en el mensaje; la barra avanza por bloques
  protected bloques(j: Job): { hechos: number; total: number } | null {
    if (j.tipo !== 'sms' || j.faltaban || !this.enInsercion(j)) return null;
    const m = /Bloque (\d+) de (\d+)( terminado)?/.exec(j.mensaje || '');
    return m ? { hechos: +m[1] - (m[3] ? 0 : 1), total: +m[2] } : null;
  }

  protected pctJob(j: Job): number {
    const bl = this.bloques(j);
    return bl ? Math.min(100, Math.floor(bl.hechos * 100 / bl.total))
      : j.faltaban ? Math.min(100, Math.floor((j.insertadas || 0) * 100 / j.faltaban)) : (j.estado === 'TERMINADO' ? 100 : 0);
  }

  protected tagJob(j: Job): string {
    return j.estado === 'TERMINADO' ? 'healthy' : ['ERROR', 'CANCELADO'].includes(j.estado) ? 'unhealthy' : 'degraded';
  }

  protected mensajeJob(j: Job): Mensaje {
    let t = j.mensaje || '', clase = 'muted';
    if (j.estado === 'REVISADO' && j.faltaban === 0 && j.tipo !== 'sms') { t = `No falta nada: las ${this.palabra(j)} del archivo ya estaban guardadas.`; clase = 'ok'; }
    else if (j.estado === 'REVISADO') t = `Ya estaban guardadas: ${fmt(j.yaExistian)} · ${j.tipo === 'sms' ? 'Sin estado' : 'Voices no las marcó'}: ${fmt(j.sinMarcar)} (no se agregan).`;
    if (j.estado === 'REVISADO' && (j.omitidas ?? 0) > 0) t += ` Se omitieron ${fmt(j.omitidas)} de hoy (desde ${fmtFecha(j.corte)}): las guarda el webhook.`;
    else if (j.estado === 'TERMINADO') { t = `${fmt(j.insertadas)} ${this.palabra(j)} insertadas · ${j.tipo === 'sms' ? 'número/texto' : 'a_num'} completado en ${fmt(j.aNum)}.`; clase = 'ok'; }
    else if (j.estado === 'ERROR') clase = 'err';
    return { texto: t, clase };
  }

  protected textoInsertar(j: Job): string {
    return j.faltaban ? `Insertar ${fmt(j.faltaban)} faltantes` : (j.tipo === 'sms' ? 'Completar número y texto' : 'Insertar faltantes');
  }

  protected puedeCancelar(j: Job): boolean {
    return (ACTIVOS.includes(j.estado) || j.estado === 'REVISADO' || j.estado === 'DETENIDO') && !this.cancelPedido;
  }

  private pintarDialogo(j: Job): void {
    const leyendo = j.estado === 'SUBIDO' || j.estado === 'LEYENDO';
    const bl = this.bloques(j);
    const archivo = `${TIPO[j.tipo] || j.tipo} · ${j.archivo}`;
    if (leyendo) this.dlg.set({ titulo: 'Leyendo el archivo', hechos: j.leidas || 0, total: 0, unidad: '', archivo });
    else if (bl) this.dlg.set({ titulo: `Completando número y texto (${fmt(j.aNum || 0)} completados)`, hechos: bl.hechos, total: bl.total, unidad: ' bloques', archivo });
    else if (this.enInsercion(j)) this.dlg.set({ titulo: 'Insertando registros faltantes', hechos: j.insertadas || 0, total: j.faltaban || 0, unidad: '', archivo });
  }

  private async seguir(id: string, mostrar: boolean): Promise<void> {
    clearTimeout(this.pollT); this.cancelPedido = false;
    if (mostrar) this.paso.set('running');
    await this.consultar(id);
  }

  private async consultar(id: string): Promise<void> {
    clearTimeout(this.pollT);
    let j: Job;
    try {
      j = aJob(await firstValueFrom(this.http.get<Recuperacion>(API.job(id))));
    } catch (e) {
      // 5xx o sin respuesta: el servidor se pausó unos minutos; la recuperación reintenta sola
      const st = (e as { status?: number }).status ?? 0;
      const actual = this.job();
      if (actual) this.job.set({ ...actual, mensaje: !st || st >= 500 ? 'El servidor está lento, reintentando...' : mensajeError(e) });
      if (st !== 401 && st !== 403 && st !== 404) this.pollT = setTimeout(() => void this.consultar(id), POLL_MS * 2);
      return;
    }
    this.job.set(j);
    this.pintarDialogo(j);
    if (ACTIVOS.includes(j.estado)) { this.pollT = setTimeout(() => void this.consultar(id), POLL_MS); return; }
    if (this.paso() === 'running') this.paso.set(null);
    if (this.cancelPedido) {
      if (j.estado === 'DETENIDO') { this.cancelTituloFin.set('Inserción detenida'); this.cancelMsg.set(j.mensaje || ''); }
      if (j.estado === 'CANCELADO') this.cancelMsg.set(`Se insertaron ${fmt(j.insertadas)} de ${fmt(j.faltaban)} registros antes de cancelar.`);
    }
    this.cancelPedido = false;
    void this.cargarHistorial();
  }

  private async retomarActivo(): Promise<void> {
    try {
      const lista = (await firstValueFrom(this.http.get<Recuperacion[]>(API.lista))).map(aJob);
      const a = lista.find(j => ACTIVOS.includes(j.estado)) || lista.find(j => j.estado === 'REVISADO' || j.estado === 'DETENIDO');
      if (a) await this.seguir(a.id, false);
    } catch { /* sin trabajos */ }
  }

  /* ---------- Diálogo: insertar / cancelar ---------- */
  protected pedirInsertar(): void { if (this.job()) this.paso.set('insert'); }

  protected async confirmarInsertar(): Promise<void> {
    const j = this.job(); if (!j) return;
    try {
      await firstValueFrom(this.http.post(API.insertar(j.id), {}));
      this.paso.set('running');
      await this.consultar(j.id);
    } catch (e) {
      this.paso.set(null);
      this.job.set({ ...j, mensaje: mensajeError(e), estado: j.estado });
    }
  }

  protected pedirCancelar(): void {
    const j = this.job();
    const subiendo = this.subiendo();
    const det = !subiendo && this.enInsercion(j);
    this.cancelTitulo.set(subiendo ? '¿Cancelar la subida?' : det ? '¿Detener la inserción?' : '¿Cancelar esta carga?');
    this.cancelOk.set(det ? 'Sí, detener' : 'Sí, cancelar');
    this.cancelTituloFin.set(det ? 'Inserción detenida' : 'Carga cancelada');
    const hechas = subiendo ? 'nada (el archivo se está subiendo)' : `${fmt(j?.insertadas)} de ${j?.faltaban == null ? '—' : fmt(j.faltaban)}`;
    this.cancelTexto.set(det
      ? `Se detendrá la inserción. Hasta ahora se insertaron ${hechas}. Lo insertado se queda y podrás seguir después con "Insertar faltantes" (el archivo se guarda 2 días).`
      : `Se descarta el archivo. Hasta ahora se insertaron ${hechas}; eso se queda. Para recuperar el resto habrá que volver a subir el reporte.`);
    this.paso.set('confirm');
  }

  protected async confirmarCancelar(): Promise<void> {
    if (this.subida) {
      this.subida.unsubscribe(); this.subida = null; this.subiendo.set(false); this.paso.set(null);
      this.msgSubida.set({ texto: 'Subida cancelada.', clase: 'muted' });
      return;
    }
    const j = this.job(); if (!j) return;
    try {
      this.cancelPedido = true;
      await firstValueFrom(this.http.post(API.cancelar(j.id), {}));
      this.cancelMsg.set(`Se insertaron ${fmt(j.insertadas)} de ${j.faltaban == null ? '—' : fmt(j.faltaban)} registros antes de cancelar.`);
      this.paso.set('cancelled');
      await this.consultar(j.id);
    } catch (e) {
      this.cancelPedido = false; this.paso.set(null);
      this.job.set({ ...j, mensaje: mensajeError(e) });
    }
  }

  protected cerrarDialogo(): void { if (this.paso() !== 'running' || !this.subiendo()) this.paso.set(null); else this.paso.set(null); }
}
