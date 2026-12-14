import { HttpErrorResponse } from '@angular/common/http';

export const fmt = (n: number | null | undefined): string => Number(n ?? 0).toLocaleString('en-US');

export const fmtFecha = (iso: string | null | undefined): string => {
  if (!iso) return '—';
  const d = new Date(iso);
  return d.toLocaleDateString('es-MX', { day: '2-digit', month: '2-digit', year: '2-digit' }) + ' · '
    + d.toLocaleTimeString('es-MX', { hour: 'numeric', minute: '2-digit' });
};

export const fmtHora = (iso: string | null | undefined): string =>
  iso ? new Date(iso).toLocaleTimeString('es-MX', { hour: '2-digit', minute: '2-digit', hour12: false }) : '—';

export const hoyLocal = (): string => new Date().toLocaleDateString('en-CA');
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
