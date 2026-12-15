import { Injectable } from '@angular/core';
import { MatDateFormats, NativeDateAdapter } from '@angular/material/core';

// Selectores de fecha en dd/mm/aaaa (nunca el mm/dd del navegador)
@Injectable()
export class FechaMxAdapter extends NativeDateAdapter {
  override parse(valor: unknown, formato?: unknown): Date | null {
    if (typeof valor === 'string') {
      const t = valor.trim();
      if (!t) return null;
      const m = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/.exec(t);
      if (!m) return this.invalid();
      const d = new Date(+m[3], +m[2] - 1, +m[1]);
      return d.getMonth() === +m[2] - 1 && d.getDate() === +m[1] ? d : this.invalid();
    }
    return super.parse(valor, formato);
  }

  override format(fecha: Date, formato: object): string {
    if ((formato as { tipo?: string }).tipo === 'campo')
      return `${String(fecha.getDate()).padStart(2, '0')}/${String(fecha.getMonth() + 1).padStart(2, '0')}/${fecha.getFullYear()}`;
    return super.format(fecha, formato);
  }
}

export const FECHA_MX_FORMATOS: MatDateFormats = {
  parse: { dateInput: { tipo: 'campo' } },
  display: {
    dateInput: { tipo: 'campo' },
    monthYearLabel: { year: 'numeric', month: 'short' },
    dateA11yLabel: { year: 'numeric', month: 'long', day: 'numeric' },
    monthYearA11yLabel: { year: 'numeric', month: 'long' },
  },
};
