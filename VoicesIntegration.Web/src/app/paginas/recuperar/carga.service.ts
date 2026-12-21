import { HttpClient, HttpEventType } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { firstValueFrom, Subscription } from 'rxjs';
import { fmt, fmtFecha, mensajeError, numerosEnTexto, plural } from '../../core/formato';
import { Recuperacion, ResumenMes } from '../../core/modelos';

export const API = {
  lista: '/api/recuperacion/',
  historial: '/api/recuperacion/historial',
  job: (id: string) => `/api/recuperacion/${id}`,
  insertar: (id: string) => `/api/recuperacion/${id}/insertar`,
  cancelar: (id: string) => `/api/recuperacion/${id}/cancelar`,
  mantenimiento: '/api/recuperacion/mantenimiento',
  faltantes: (dias: number) => `/api/reportes/faltantes?dias=${dias}`,
  resumenMes: (anio: number, mes: number, tipo: string) => `/api/resumen/mes?anio=${anio}&mes=${mes}&tipo=${encodeURIComponent(tipo)}`,
  recalcular: '/api/resumen/recalcular',
};
const POLL_MS = 3000;
export const ACTIVOS = ['SUBIDO', 'LEYENDO', 'POR_INSERTAR', 'INSERTANDO'];
export const TIPO: Record<string, string> = { blaster: 'Llamadas', sms: 'SMS' };
export type Tipo = 'blaster' | 'sms';

// Texto y color de cada estado (píldora)
export const ESTADOS: Record<string, { texto: string; clase: 'ok' | 'aviso' | 'error' | 'proceso' | '' }> = {
  TERMINADO: { texto: 'Terminado', clase: 'ok' },
  CANCELADO: { texto: 'Cancelado', clase: 'aviso' },
  ERROR: { texto: 'Error', clase: 'error' },
  DETENIDO: { texto: 'Detenido', clase: 'aviso' },
  REVISADO: { texto: 'Revisado', clase: 'proceso' },
  SUBIDO: { texto: 'Subido', clase: 'proceso' },
  LEYENDO: { texto: 'Leyendo', clase: 'proceso' },
  POR_INSERTAR: { texto: 'En cola', clase: 'proceso' },
  INSERTANDO: { texto: 'Insertando', clase: 'proceso' },
};
export const estado = (e: string) => ESTADOS[e] ?? { texto: e, clase: '' as const };

// Lo mismo que manda la API, con nombres cortos para la pantalla
export interface Job {
  id: string; subido: string; tipo: Tipo; archivo: string; estado: string; usuario: string | null;
  leidas: number; faltaban: number | null; insertadas: number | null; mensaje: string | null;
  fechaMin: string | null; fechaMax: string | null; yaExistian: number | null; sinMarcar: number | null;
  aNum: number | null; omitidas: number | null; corte: string | null;
}
export const aJob = (j: Recuperacion): Job => ({
  id: j.jobId, subido: j.fechaSubida, tipo: (j.canal || 'BLASTER').toLowerCase() as Tipo, archivo: j.archivo || '',
  estado: j.estado, usuario: j.usuario, leidas: j.filasLeidas, faltaban: j.faltantes, insertadas: j.insertadas, mensaje: j.mensaje,
  fechaMin: j.desde, fechaMax: j.hasta, yaExistian: j.yaExistian, sinMarcar: j.filasSinMarcar, aNum: j.aNumActualizados,
  omitidas: j.omitidas, corte: j.corte,
});

export const palabra = (j: Pick<Job, 'tipo'>) => (j.tipo === 'sms' ? 'mensajes' : 'llamadas');
export const insertadasTexto = (j: Pick<Job, 'tipo'>, n: number | null | undefined) =>
  j.tipo === 'sms' ? plural(n, 'mensaje insertado', 'mensajes insertados') : plural(n, 'llamada insertada', 'llamadas insertadas');

export const enInsercion = (j: Job | null) => !!j && (j.estado === 'POR_INSERTAR' || j.estado === 'INSERTANDO');

export function puedeInsertar(j: Job): boolean {
  return (j.estado === 'REVISADO' || j.estado === 'DETENIDO' || (j.estado === 'ERROR' && j.faltaban != null)) && ((j.faltaban ?? 0) > 0 || j.tipo === 'sms');
}

export function textoInsertar(j: Job): string {
  return j.faltaban ? `Insertar ${fmt(j.faltaban)} faltantes` : (j.tipo === 'sms' ? 'Completar número y texto' : 'Insertar faltantes');
}

// SMS sin faltantes: el SP avisa "Bloque X de Y" en el mensaje; la barra avanza por bloques
export function bloques(j: Job): { hechos: number; total: number } | null {
  if (j.tipo !== 'sms' || j.faltaban || !enInsercion(j)) return null;
  const m = /Bloque (\d+) de (\d+)( terminado)?/.exec(j.mensaje || '');
  return m ? { hechos: +m[1] - (m[3] ? 0 : 1), total: +m[2] } : null;
}

export function pctJob(j: Job): number {
  const bl = bloques(j);
  return bl ? Math.min(100, Math.floor(bl.hechos * 100 / bl.total))
    : j.faltaban ? Math.min(100, Math.floor((j.insertadas || 0) * 100 / j.faltaban)) : (j.estado === 'TERMINADO' ? 100 : 0);
}

export interface Mensaje { texto: string; clase: 'ok' | 'error' | 'aviso' | 'muted' }

// Mensaje de la carga (con separador de miles y concordancia correcta)
export function mensajeJob(j: Job): Mensaje {
  let t = numerosEnTexto(j.mensaje || ''), clase: Mensaje['clase'] = 'muted';
  if (j.estado === 'REVISADO' && j.faltaban === 0 && j.tipo !== 'sms') { t = `No falta nada: las ${palabra(j)} del archivo ya estaban guardadas.`; clase = 'ok'; }
  else if (j.estado === 'REVISADO') {
    t = `Faltan ${plural(j.faltaban, j.tipo === 'sms' ? 'mensaje' : 'llamada', palabra(j))}. Ya estaban guardadas: ${fmt(j.yaExistian)} · `
      + `${j.tipo === 'sms' ? 'Sin estado' : 'Voices no las marcó'}: ${fmt(j.sinMarcar)} (no se agregan).`;
  }
  if (j.estado === 'REVISADO' && (j.omitidas ?? 0) > 0) t += ` Se omitieron ${fmt(j.omitidas)} de hoy (desde ${fmtFecha(j.corte)}): las guarda el webhook.`;
  else if (j.estado === 'TERMINADO') {
    t = `${insertadasTexto(j, j.insertadas)} · ${j.tipo === 'sms' ? 'número y texto' : 'a_num'} completado en ${fmt(j.aNum)}.`;
    clase = 'ok';
  }
  else if (j.estado === 'ERROR') clase = 'error';
  else if (j.estado === 'CANCELADO' || j.estado === 'DETENIDO') clase = 'aviso';
  return { texto: t, clase };
}

// Carga activa: subir, seguir el avance, insertar y detener/cancelar. Lo usan la página y el asistente.
// Es de toda la aplicación: la subida sigue aunque se cierre el asistente, se cambie de página o venza la sesión.
@Injectable({ providedIn: 'root' })
export class CargaService {
  private readonly http = inject(HttpClient);

  readonly job = signal<Job | null>(null);
  readonly subiendo = signal(false);
  readonly subida = signal({ hechos: 0, total: 0 });   // bytes
  readonly archivoSubiendo = signal('');
  readonly errorSubida = signal<string | null>(null);   // falló una subida que iba en segundo plano
  // Sube cada vez que una carga queda en un estado estable: la página recarga el historial y los faltantes
  readonly cambio = signal(0);

  private sub: Subscription | null = null;
  private pollT: ReturnType<typeof setTimeout> | undefined;
  private rechazar: ((e: unknown) => void) | null = null;

  private siguiendo: string | null = null;   // id de la carga que se consulta cada pocos segundos
  private enPagina = false;

  // Al cerrar o recargar la pestaña del navegador la subida sí se pierde: se avisa
  private readonly avisarSalida = (e: BeforeUnloadEvent) => e.preventDefault();

  // La página de Recuperación avisa cuándo se abre y se cierra: fuera de ella no se consulta el avance
  entrar(): void { this.enPagina = true; }
  salir(): void { this.enPagina = false; this.cerrar(); }

  private finSubida(): void {
    this.sub = null; this.rechazar = null; this.subiendo.set(false);
    window.removeEventListener('beforeunload', this.avisarSalida);
  }

  /* ---------- Resumen diario de un mes (para marcar en amarillo los días con faltantes) ---------- */
  resumenMes(anio: number, mes: number, tipo: Tipo): Promise<ResumenMes> {
    return firstValueFrom(this.http.get<ResumenMes>(API.resumenMes(anio, mes, tipo === 'sms' ? 'SMS' : 'Llamadas')));
  }

  /* ---------- Subir ---------- */
  subir(archivo: File, tipo: Tipo): Promise<string> {
    if (this.subiendo()) return Promise.reject(new Error('Ya se está subiendo otro archivo. Espera a que termine.'));
    const fd = new FormData();
    fd.append('canal', tipo.toUpperCase());
    fd.append('archivo', archivo, archivo.name);
    this.subiendo.set(true);
    this.subida.set({ hechos: 0, total: archivo.size });
    this.archivoSubiendo.set(archivo.name);
    this.errorSubida.set(null);
    window.addEventListener('beforeunload', this.avisarSalida);
    return new Promise<string>((resolve, reject) => {
      this.rechazar = reject;
      this.sub = this.http.post<{ jobId: string }>(API.lista, fd, { reportProgress: true, observe: 'events' }).subscribe({
        next: ev => {
          if (ev.type === HttpEventType.UploadProgress) this.subida.set({ hechos: ev.loaded, total: ev.total ?? archivo.size });
          if (ev.type === HttpEventType.Response) {
            this.finSubida();
            const id = ev.body!.jobId;
            if (this.enPagina) void this.seguir(id);
            this.cambio.update(n => n + 1);
            resolve(id);
          }
        },
        error: e => { this.finSubida(); this.errorSubida.set(mensajeError(e)); reject(e); },
      });
    });
  }

  cancelarSubida(): void {
    const rechazar = this.rechazar;
    this.sub?.unsubscribe();
    this.finSubida();
    rechazar?.(new Error('Subida cancelada.'));
  }

  /* ---------- Seguir el avance ---------- */
  async seguir(id: string): Promise<void> {
    this.siguiendo = id;
    await this.consultar(id);
  }

  private async consultar(id: string): Promise<void> {
    clearTimeout(this.pollT);
    let j: Job;
    try {
      j = aJob(await firstValueFrom(this.http.get<Recuperacion>(API.job(id))));
    } catch (e) {
      if (this.siguiendo !== id) return;
      // 5xx o sin respuesta: el servidor se pausó unos minutos; la recuperación reintenta sola
      const st = (e as { status?: number }).status ?? 0;
      const actual = this.job();
      if (actual?.id === id) this.job.set({ ...actual, mensaje: !st || st >= 500 ? 'El servidor está lento, reintentando...' : mensajeError(e) });
      if (st !== 401 && st !== 403 && st !== 404) this.pollT = setTimeout(() => void this.consultar(id), POLL_MS * 2);
      return;
    }
    if (this.siguiendo !== id) return;   // mientras respondía se cerró o se abrió otra carga
    const antes = this.job();
    this.job.set(j);
    if (ACTIVOS.includes(j.estado)) { this.pollT = setTimeout(() => void this.consultar(id), POLL_MS); return; }
    if (!antes || antes.id !== j.id || antes.estado !== j.estado) this.cambio.update(n => n + 1);
  }

  // Al abrir la página: la carga que esté corriendo (o revisada esperando insertar)
  async retomarActivo(): Promise<void> {
    try {
      const lista = (await firstValueFrom(this.http.get<Recuperacion[]>(API.lista))).map(aJob);
      const a = lista.find(j => ACTIVOS.includes(j.estado)) || lista.find(j => j.estado === 'REVISADO' || j.estado === 'DETENIDO');
      if (a) await this.seguir(a.id);
    } catch { /* sin cargas */ }
  }

  cerrar(): void { this.siguiendo = null; clearTimeout(this.pollT); this.job.set(null); }

  /* ---------- Insertar / detener / cancelar ---------- */
  async insertar(): Promise<void> {
    const j = this.job(); if (!j) return;
    await firstValueFrom(this.http.post(API.insertar(j.id), {}));
    await this.consultar(j.id);
  }

  // Devuelve el título y el texto del resultado
  async cancelar(): Promise<{ titulo: string; texto: string }> {
    const j = this.job()!;
    const detener = enInsercion(j);
    await firstValueFrom(this.http.post(API.cancelar(j.id), {}));
    await this.consultar(j.id);
    const fin = this.job() ?? j;
    if (fin.estado === 'DETENIDO' || detener)
      return { titulo: 'Inserción detenida', texto: numerosEnTexto(fin.mensaje || '') || `Se insertaron ${fmt(fin.insertadas)} de ${fmt(fin.faltaban)}.` };
    return { titulo: 'Carga cancelada', texto: `Se insertaron ${fmt(fin.insertadas)} de ${fin.faltaban == null ? '—' : fmt(fin.faltaban)} registros antes de cancelar.` };
  }

  textoCancelar(): { titulo: string; texto: string; ok: string } {
    const j = this.job();
    const det = enInsercion(j);
    const hechas = `${fmt(j?.insertadas)} de ${j?.faltaban == null ? '—' : fmt(j.faltaban)}`;
    return det
      ? { titulo: '¿Detener la inserción?', ok: 'Sí, detener',
          texto: `Se detendrá la inserción. Hasta ahora se insertaron ${hechas}. Lo insertado se queda y podrás seguir después con "Insertar faltantes" (el archivo se guarda 2 días).` }
      : { titulo: '¿Cancelar esta carga?', ok: 'Sí, cancelar',
          texto: `Se descarta el archivo. Hasta ahora se insertaron ${hechas}; eso se queda. Para recuperar el resto habrá que volver a subir el reporte.` };
  }

  puedeCancelar(j: Job): boolean {
    return ACTIVOS.includes(j.estado) || j.estado === 'REVISADO' || j.estado === 'DETENIDO';
  }
}
