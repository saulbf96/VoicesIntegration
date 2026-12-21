import { fmt, fmtDma, isoLocal } from '../../../core/formato';
import { CanalDia, DiaFaltantes } from '../../../core/modelos';
import { Tipo } from '../carga.service';

export const EXTENSIONES = ['.csv', '.zip'];
export const MAX_BYTES = 6 * 1024 ** 3;   // igual que Recovery:MaxFileGb en la API

// null = archivo válido; si no, el motivo
export function validarArchivo(f: { name: string; size: number } | null, maxBytes = MAX_BYTES): string | null {
  if (!f) return 'Elige el reporte de Voices.';
  const ext = f.name.slice(f.name.lastIndexOf('.')).toLowerCase();
  if (!f.name.includes('.') || !EXTENSIONES.includes(ext)) return 'Solo se aceptan archivos .csv o .zip.';
  if (f.size <= 0) return 'El archivo está vacío.';
  if (f.size > maxBytes) return `El archivo pesa más de ${fmt(maxBytes / 1024 ** 3)} GB.`;
  return null;
}

export const canalDe = (d: DiaFaltantes | undefined, tipo: Tipo | null): CanalDia | undefined =>
  tipo ? d?.canales.find(c => c.canal === tipo.toUpperCase()) : undefined;

// Tarjeta de un día en el paso 2
export interface TarjetaDia {
  fecha: string;
  elegible: boolean;
  texto: string;
  clase: 'ok' | 'aviso' | 'proceso' | 'neutro';
}

export function tarjetaDia(d: DiaFaltantes, tipo: Tipo | null): TarjetaDia {
  if (d.hoy) return { fecha: d.fecha, elegible: false, texto: 'Lo guarda el webhook', clase: 'neutro' };
  const c = canalDe(d, tipo);
  switch (c?.estado) {
    case 'COMPLETO': return { fecha: d.fecha, elegible: true, texto: 'Completo', clase: 'ok' };
    case 'FALTA_SUBIR': return { fecha: d.fecha, elegible: true, texto: `Faltan ${c.faltanEsEstimado ? '~' : ''}${fmt(c.faltan)}`, clase: 'aviso' };
    case 'FALTA_INSERTAR': return { fecha: d.fecha, elegible: true, texto: `Falta insertar ${fmt(c.faltan)}`, clase: 'aviso' };
    case 'RECUPERANDO': return { fecha: d.fecha, elegible: true, texto: 'Recuperando', clase: 'proceso' };
    case 'SIN_DATOS': return { fecha: d.fecha, elegible: true, texto: 'Sin datos', clase: 'aviso' };
    case 'ESPERANDO_BANDEJA': return { fecha: d.fecha, elegible: false, texto: 'Esperando bandeja', clase: 'neutro' };
    default: return { fecha: d.fecha, elegible: true, texto: 'Sin revisar', clase: 'neutro' };
  }
}

/* ---------- "Elegir otra fecha": un día o un rango (máximo 7 días seguidos) ---------- */
export const MAX_DIAS_RANGO = 7;   // límite del reporte de Voices (igual que la API)
export interface Rango { desde: string; hasta: string }   // AAAA-MM-DD

export const diasDelRango = (r: Rango): number =>
  Math.round((new Date(r.hasta + 'T00:00:00').getTime() - new Date(r.desde + 'T00:00:00').getTime()) / 864e5) + 1;

// null = rango válido; si no, el motivo. Las fechas AAAA-MM-DD se comparan como texto.
export function validarRango(r: Rango | null, hoy: string = isoLocal(new Date())): string | null {
  if (!r?.desde || !r.hasta) return 'Elige la fecha.';
  if (r.hasta < r.desde) return 'La fecha final es antes de la inicial.';
  if (r.hasta >= hoy) return 'Hoy no se recupera: el webhook lo sigue guardando.';
  if (diasDelRango(r) > MAX_DIAS_RANGO) return `Máximo ${MAX_DIAS_RANGO} días seguidos (es el límite del reporte de Voices).`;
  return null;
}

export const textoRango = (r: Rango): string => (r.desde === r.hasta ? fmtDma(r.desde) : `${fmtDma(r.desde)} al ${fmtDma(r.hasta)}`);

// ¿Las fechas que trae el archivo (las sabe la API al revisarlo) corresponden a las elegidas?
//  'si' = el archivo cubre todas; 'parcial' = cubre algunas; 'no' = ninguna; null = aún no se sabe
export function coincidenFechas(fechaMin: string | null, fechaMax: string | null, r: Rango | null): 'si' | 'parcial' | 'no' | null {
  if (!r || !fechaMin) return null;
  const a = fechaMin.slice(0, 10), b = (fechaMax ?? fechaMin).slice(0, 10);
  if (b < r.desde || a > r.hasta) return 'no';
  return a <= r.desde && b >= r.hasta ? 'si' : 'parcial';
}

// Paso por paso: no se avanza sin tipo, sin un día elegible (o un rango válido) ni sin un archivo válido
export interface Seleccion { tipo: Tipo | null; dia: string | null; archivo: { name: string; size: number } | null; rango?: Rango | null }

export function pasoCompleto(paso: 0 | 1 | 2, s: Seleccion, dias: DiaFaltantes[], hoy?: string): boolean {
  if (paso === 0) return !!s.tipo;
  if (paso === 1) {
    if (s.tipo && s.rango) return validarRango(s.rango, hoy) === null;
    if (!s.tipo || !s.dia) return false;
    const d = dias.find(x => x.fecha === s.dia);
    return d ? tarjetaDia(d, s.tipo).elegible : false;
  }
  return validarArchivo(s.archivo) === null;
}

// Los últimos 7 días (hoy primero) aunque la API no haya respondido
export function ultimos7(dias: DiaFaltantes[], hoy: Date = new Date()): DiaFaltantes[] {
  const r: DiaFaltantes[] = [];
  for (let i = 0; i < 7; i++) {
    const f = new Date(hoy.getFullYear(), hoy.getMonth(), hoy.getDate() - i);
    const iso = `${f.getFullYear()}-${String(f.getMonth() + 1).padStart(2, '0')}-${String(f.getDate()).padStart(2, '0')}`;
    r.push(dias.find(d => d.fecha === iso) ?? { fecha: iso, hoy: i === 0, conFaltantes: false, totalFaltan: 0, canales: [] });
  }
  return r;
}
