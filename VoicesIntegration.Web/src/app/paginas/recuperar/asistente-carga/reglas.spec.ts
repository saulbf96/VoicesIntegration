import { DiaFaltantes } from '../../../core/modelos';
import { coincidenFechas, diasDelRango, MAX_DIAS_RANGO, pasoCompleto, tarjetaDia, textoRango, ultimos7, validarArchivo, validarRango } from './reglas';

const dia = (fecha: string, estado: string, extra: Partial<DiaFaltantes> = {}): DiaFaltantes => ({
  fecha, hoy: false, conFaltantes: estado !== 'COMPLETO', totalFaltan: 0,
  canales: [
    { canal: 'BLASTER', estado: estado as never, guardados: 100, faltan: 3120, faltanEsEstimado: true, enVoices: 0, minutosSinServicio: 30, cortes: [] },
    { canal: 'SMS', estado: 'COMPLETO', guardados: 10, faltan: 0, faltanEsEstimado: false, enVoices: 10, minutosSinServicio: 0, cortes: [] },
  ],
  ...extra,
});

describe('validarArchivo', () => {
  it('pide un archivo', () => expect(validarArchivo(null)).toBe('Elige el reporte de Voices.'));
  it('acepta .csv y .zip sin importar mayúsculas', () => {
    expect(validarArchivo({ name: 'reporte.csv', size: 10 })).toBeNull();
    expect(validarArchivo({ name: 'REPORTE.ZIP', size: 10 })).toBeNull();
  });
  it('rechaza otras extensiones', () => {
    expect(validarArchivo({ name: 'reporte.xlsx', size: 10 })).toBe('Solo se aceptan archivos .csv o .zip.');
    expect(validarArchivo({ name: 'csv', size: 10 })).toBe('Solo se aceptan archivos .csv o .zip.');
  });
  it('rechaza vacío o demasiado grande', () => {
    expect(validarArchivo({ name: 'a.csv', size: 0 })).toBe('El archivo está vacío.');
    expect(validarArchivo({ name: 'a.csv', size: 11 }, 10)).toContain('pesa más de');
  });
});

describe('tarjetaDia', () => {
  it('hoy no se puede elegir', () => {
    const t = tarjetaDia(dia('2026-12-15', 'HOY', { hoy: true }), 'blaster');
    expect(t.elegible).toBe(false);
    expect(t.texto).toBe('Lo guarda el webhook');
  });
  it('con faltantes en amarillo con el estimado y separador de miles', () => {
    expect(tarjetaDia(dia('2026-12-14', 'FALTA_SUBIR'), 'blaster')).toEqual({ fecha: '2026-12-14', elegible: true, texto: 'Faltan ~3,120', clase: 'aviso' });
  });
  it('completo en verde (según el tipo elegido)', () => {
    expect(tarjetaDia(dia('2026-12-14', 'FALTA_SUBIR'), 'sms')).toMatchObject({ texto: 'Completo', clase: 'ok' });
  });
  it('esperando bandeja no se puede elegir', () => {
    expect(tarjetaDia(dia('2026-12-14', 'ESPERANDO_BANDEJA'), 'blaster').elegible).toBe(false);
    expect(tarjetaDia(dia('2026-12-14', 'SIN_DATOS'), 'blaster')).toMatchObject({ elegible: true, texto: 'Sin datos' });
  });
});

describe('pasoCompleto (no deja avanzar sin tipo, día y archivo válido)', () => {
  const dias = [dia('2026-12-15', 'HOY', { hoy: true }), dia('2026-12-14', 'FALTA_SUBIR'), dia('2026-12-13', 'ESPERANDO_BANDEJA')];
  const archivo = { name: 'r.csv', size: 5 };

  it('paso 1 pide tipo', () => {
    expect(pasoCompleto(0, { tipo: null, dia: null, archivo: null }, dias)).toBe(false);
    expect(pasoCompleto(0, { tipo: 'sms', dia: null, archivo: null }, dias)).toBe(true);
  });
  it('paso 2 pide un día elegible', () => {
    expect(pasoCompleto(1, { tipo: 'blaster', dia: null, archivo: null }, dias)).toBe(false);
    expect(pasoCompleto(1, { tipo: 'blaster', dia: '2026-12-15', archivo: null }, dias)).toBe(false);
    expect(pasoCompleto(1, { tipo: 'blaster', dia: '2026-12-13', archivo: null }, dias)).toBe(false);
    expect(pasoCompleto(1, { tipo: 'blaster', dia: '2026-12-14', archivo: null }, dias)).toBe(true);
  });
  it('paso 3 pide archivo válido', () => {
    expect(pasoCompleto(2, { tipo: 'blaster', dia: '2026-12-14', archivo: null }, dias)).toBe(false);
    expect(pasoCompleto(2, { tipo: 'blaster', dia: '2026-12-14', archivo: { name: 'r.pdf', size: 5 } }, dias)).toBe(false);
    expect(pasoCompleto(2, { tipo: 'blaster', dia: '2026-12-14', archivo }, dias)).toBe(true);
  });
});

describe('ultimos7', () => {
  it('siempre da 7 días con hoy primero aunque la API no responda', () => {
    const r = ultimos7([], new Date(2026, 0, 3));
    expect(r.map(d => d.fecha)).toEqual(['2026-01-03', '2026-01-02', '2026-01-01', '2025-12-31', '2025-12-30', '2025-12-29', '2025-12-28']);
    expect(r[0].hoy).toBe(true);
    expect(tarjetaDia(r[1], 'blaster')).toMatchObject({ elegible: true, texto: 'Sin revisar' });
  });
});

describe('rango de días (Elegir otra fecha)', () => {
  const hoy = '2026-12-15';

  it('el límite es 7 días seguidos, igual que el reporte de Voices', () => {
    expect(MAX_DIAS_RANGO).toBe(7);
    expect(diasDelRango({ desde: '2026-12-01', hasta: '2026-12-07' })).toBe(7);
    expect(validarRango({ desde: '2026-12-01', hasta: '2026-12-07' }, hoy)).toBeNull();
    expect(validarRango({ desde: '2026-12-01', hasta: '2026-12-08' }, hoy)).toContain('Máximo 7');
  });

  it('cruza fin de mes sin equivocarse en los días', () => {
    expect(diasDelRango({ desde: '2026-11-28', hasta: '2026-12-04' })).toBe(7);
    expect(validarRango({ desde: '2026-11-28', hasta: '2026-12-04' }, hoy)).toBeNull();
    expect(validarRango({ desde: '2026-11-27', hasta: '2026-12-04' }, hoy)).toContain('Máximo 7');
  });

  it('un solo día vale; hoy, fechas al revés o incompletas no', () => {
    expect(validarRango({ desde: '2026-12-14', hasta: '2026-12-14' }, hoy)).toBeNull();
    expect(validarRango({ desde: '2026-12-15', hasta: '2026-12-15' }, hoy)).toContain('Hoy');
    expect(validarRango({ desde: '2026-12-10', hasta: '2026-12-08' }, hoy)).toContain('antes');
    expect(validarRango({ desde: '2026-12-10', hasta: '' }, hoy)).not.toBeNull();
    expect(validarRango(null, hoy)).not.toBeNull();
  });

  it('el paso 2 se completa con un rango válido aunque no haya tarjeta elegida', () => {
    const base = { tipo: 'blaster' as const, dia: null, archivo: null };
    expect(pasoCompleto(1, { ...base, rango: { desde: '2026-09-01', hasta: '2026-09-03' } }, [], hoy)).toBe(true);
    expect(pasoCompleto(1, { ...base, rango: { desde: '2026-09-01', hasta: '2026-09-09' } }, [], hoy)).toBe(false);
    expect(pasoCompleto(1, { ...base, tipo: null, rango: { desde: '2026-09-01', hasta: '2026-09-03' } }, [], hoy)).toBe(false);
  });

  it('texto en dd/mm/aaaa', () => {
    expect(textoRango({ desde: '2026-12-01', hasta: '2026-12-01' })).toBe('01/12/2026');
    expect(textoRango({ desde: '2026-11-28', hasta: '2026-12-04' })).toBe('28/11/2026 al 04/12/2026');
  });

  it('valida que el archivo corresponda a las fechas elegidas', () => {
    const r = { desde: '2026-12-08', hasta: '2026-12-10' };
    expect(coincidenFechas('2026-12-07T00:01:00', '2026-12-11T23:00:00', r)).toBe('si');
    expect(coincidenFechas('2026-12-09T08:00:00', '2026-12-12T10:00:00', r)).toBe('parcial');
    expect(coincidenFechas('2026-12-01T08:00:00', '2026-12-05T10:00:00', r)).toBe('no');
    expect(coincidenFechas('2026-12-11T08:00:00', null, r)).toBe('no');
    expect(coincidenFechas(null, null, r)).toBeNull();
    expect(coincidenFechas('2026-12-08T08:00:00', '2026-12-08T09:00:00', null)).toBeNull();
  });
});
