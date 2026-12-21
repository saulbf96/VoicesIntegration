import { fmt } from '../../../core/formato';
import { ResumenDia } from '../../../core/modelos';

// Celda del calendario mensual (lunes a domingo)
export interface Celda {
  fecha: string;            // AAAA-MM-DD
  dia: number;
  estado: 'completo' | 'faltan' | 'sin-datos' | 'sin-calcular' | 'hoy' | 'futuro';
  texto: string;
  resumen: ResumenDia | null;
}

const iso = (a: number, m: number, d: number) => `${a}-${String(m).padStart(2, '0')}-${String(d).padStart(2, '0')}`;

export function celda(fecha: string, hoy: string, r: ResumenDia | undefined): Celda {
  const dia = +fecha.slice(8);
  if (fecha > hoy) return { fecha, dia, estado: 'futuro', texto: '', resumen: null };
  if (fecha === hoy) return { fecha, dia, estado: 'hoy', texto: 'Webhook', resumen: null };
  if (!r) return { fecha, dia, estado: 'sin-calcular', texto: 'Sin calcular', resumen: null };
  if (r.faltantes > 0) return { fecha, dia, estado: 'faltan', texto: `Faltan ${r.faltantesEsEstimado ? '~' : ''}${fmt(r.faltantes)}`, resumen: r };
  // 0 faltantes pero estimado = ese día la API estuvo sin servicio y no se sabe qué faltó
  if (r.faltantesEsEstimado) return { fecha, dia, estado: 'sin-datos', texto: 'Sin datos', resumen: r };
  return { fecha, dia, estado: 'completo', texto: 'Completo', resumen: r };
}

// Semanas del mes (lunes primero). null = hueco antes del día 1 o después del último.
export function semanas(anio: number, mes: number, hoy: string, dias: ResumenDia[]): (Celda | null)[][] {
  const porFecha = new Map(dias.map(d => [d.fecha, d]));
  const total = new Date(anio, mes, 0).getDate();
  const hueco = (new Date(anio, mes - 1, 1).getDay() + 6) % 7;   // lunes = 0
  const lista: (Celda | null)[] = Array(hueco).fill(null);
  for (let d = 1; d <= total; d++) { const f = iso(anio, mes, d); lista.push(celda(f, hoy, porFecha.get(f))); }
  while (lista.length % 7) lista.push(null);
  const r: (Celda | null)[][] = [];
  for (let i = 0; i < lista.length; i += 7) r.push(lista.slice(i, i + 7));
  return r;
}

// Mes anterior / siguiente. No se pasa del mes de hoy.
export function moverMes(anio: number, mes: number, delta: number, hoy: string): { anio: number; mes: number } | null {
  const d = new Date(anio, mes - 1 + delta, 1);
  const a = d.getFullYear(), m = d.getMonth() + 1;
  return iso(a, m, 1) > hoy.slice(0, 8) + '01' ? null : { anio: a, mes: m };
}

// Resumen del mes arriba del calendario
export function resumenDelMes(celdas: (Celda | null)[][]) {
  const todas = celdas.flat().filter((c): c is Celda => !!c);
  const conFaltantes = todas.filter(c => c.estado === 'faltan');
  return {
    diasConFaltantes: conFaltantes.length,
    totalFaltantes: conFaltantes.reduce((s, c) => s + (c.resumen?.faltantes ?? 0), 0),
    hayEstimados: conFaltantes.some(c => c.resumen?.faltantesEsEstimado),
    completos: todas.filter(c => c.estado === 'completo').length,
    sinDatos: todas.filter(c => c.estado === 'sin-datos').length,
    sinCalcular: todas.filter(c => c.estado === 'sin-calcular').length,
  };
}

// Número corto para el celular: 845 · 1.2k · 18k
export const corto = (n: number): string => (n >= 10_000 ? `${Math.round(n / 1000)}k` : n >= 1000 ? `${(n / 1000).toFixed(1)}k` : String(n));
