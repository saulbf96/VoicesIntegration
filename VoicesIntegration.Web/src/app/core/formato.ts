import { HttpErrorResponse } from '@angular/common/http';

// Números con separador de miles (es-MX): 12,345
export const fmt = (n: number | null | undefined): string => Number(n ?? 0).toLocaleString('es-MX', { maximumFractionDigits: 0 });

const MESES = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'sep', 'oct', 'nov', 'dic'];
const DIAS = ['dom', 'lun', 'mar', 'mié', 'jue', 'vie', 'sáb'];

const aFecha = (x: string | Date): Date => (x instanceof Date ? x : /^\d{4}-\d{2}-\d{2}$/.test(x) ? new Date(x + 'T00:00:00') : new Date(x));

// "11 dic 2026"
export const fmtDia = (x: string | Date | null | undefined): string => {
  if (!x) return '—';
  const d = aFecha(x);
  return isNaN(+d) ? '—' : `${d.getDate()} ${MESES[d.getMonth()]} ${d.getFullYear()}`;
};

// "12:29 p. m."
export const fmtHora12 = (x: string | Date | null | undefined): string => {
  if (!x) return '—';
  const d = aFecha(x);
  if (isNaN(+d)) return '—';
  const h = d.getHours();
  return `${h % 12 || 12}:${String(d.getMinutes()).padStart(2, '0')} ${h < 12 ? 'a. m.' : 'p. m.'}`;
};

// "11 dic 2026 · 12:29 p. m." (nunca 12/11/26)
export const fmtFecha = (x: string | Date | null | undefined): string => (x ? `${fmtDia(x)} · ${fmtHora12(x)}` : '—');

export const diaSemana = (x: string | Date): string => DIAS[aFecha(x).getDay()];

// 1 llamada insertada / 2 llamadas insertadas; 1 mensaje insertado / 2 mensajes insertados
export const plural = (n: number | null | undefined, uno: string, varios: string): string =>
  `${fmt(n)} ${Number(n ?? 0) === 1 ? uno : varios}`;

// Pone separador de miles a los números sueltos de un texto del servidor ("57268 llamadas" → "57,268 llamadas").
// No toca fechas, horas, IDs ni números que ya traen separador.
export const numerosEnTexto = (t: string): string =>
  t.replace(/(?<![\w\-\/:.,])\d{4,}(?![\w\-\/:]|[.,]\d)/g, n => fmt(+n))
    .replace(/\bllamadas insertados\b/g, 'llamadas insertadas')
    .replace(/\bmensajes insertadas\b/g, 'mensajes insertados');

export const fmtPeso =(bytes: number): string =>
  bytes >= 1073741824 ? `${(bytes / 1073741824).toLocaleString('es-MX', { maximumFractionDigits: 1 })} GB`
    : bytes >= 1048576 ? `${(bytes / 1048576).toLocaleString('es-MX', { maximumFractionDigits: 1 })} MB`
      : `${Math.max(1, Math.round(bytes / 1024)).toLocaleString('es-MX')} KB`;

// "Saúl Basilio" → "SB"
export const iniciales = (nombre: string | null | undefined): string =>
  (nombre ?? '').trim().split(/\s+/).filter(Boolean).slice(0, 2).map(p => p[0]!.toUpperCase()).join('') || '?';

export const fmtHora = (iso: string | null | undefined): string =>
  iso ? new Date(iso).toLocaleTimeString('es-MX', { hour: '2-digit', minute: '2-digit', hour12: false }) : '—';

export const hoyLocal = (): string => new Date().toLocaleDateString('en-CA');
// Fecha local como AAAA-MM-DD (para la API), sin pasar por UTC
export const isoLocal = (d: Date): string =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
export const ayerLocal = (): string => new Date(Date.now() - 864e5).toLocaleDateString('en-CA');

export const nombreCorto = (f: string): string => (f.length > 36 ? f.slice(0, 26) + '…' + f.slice(-12) : f);

// Mensaje entendible de un error de la API (ProblemDetails: title / detail)
export function mensajeError(e: unknown): string {
  if (e instanceof HttpErrorResponse) {
    if (e.status === 0) return 'No hay conexión con el servidor. Revisa tu red e intenta de nuevo.';
    const b = e.error as { detail?: string; title?: string } | null;
    if (b && typeof b === 'object' && (b.detail || b.title)) return b.detail || b.title || '';
    if (e.status === 401) return 'Tu sesión terminó. Vuelve a entrar.';
    if (e.status === 403) return 'Tu usuario no tiene permiso para esto.';
    if (e.status >= 500) return 'El servidor tuvo un problema. Intenta en un momento.';
    return 'Error ' + e.status;
  }
  return e instanceof Error ? e.message : 'Ocurrió un error inesperado.';
}

// Páginas para el paginador: 1 … 4 5 6 … 20
export function paginas(actual: number, total: number): (number | null)[] {
  const r: (number | null)[] = [];
  for (let i = 1; i <= total; i++) {
    if (total > 7 && i > 1 && i < total && Math.abs(i - actual) > 1) {
      if (i === 2 || i === total - 1) r.push(null);
      continue;
    }
    r.push(i);
  }
  return r;
}

// "AAAA-MM-DD" o Date → "dd/mm/aaaa"
export const fmtDma = (x: string | Date | null | undefined): string => {
  if (!x) return '—';
  const d = aFecha(x);
  return isNaN(+d) ? '—' : `${String(d.getDate()).padStart(2, '0')}/${String(d.getMonth() + 1).padStart(2, '0')}/${d.getFullYear()}`;
};

const MESES_LARGOS = ['Enero', 'Febrero', 'Marzo', 'Abril', 'Mayo', 'Junio', 'Julio', 'Agosto', 'Septiembre', 'Octubre', 'Noviembre', 'Diciembre'];
// (2026, 12) → "Diciembre 2026"
export const nombreMes = (anio: number, mes: number): string => `${MESES_LARGOS[mes - 1]} ${anio}`;

// "lunes 14/12/2026"
const DIAS_LARGOS = ['domingo', 'lunes', 'martes', 'miércoles', 'jueves', 'viernes', 'sábado'];
export const fmtDiaLargo = (x: string): string => `${DIAS_LARGOS[aFecha(x).getDay()]} ${fmtDma(x)}`;
