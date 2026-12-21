import { ResumenDia } from '../../../core/modelos';
import { celda, corto, moverMes, resumenDelMes, semanas } from './calendario';

const r = (fecha: string, faltantes: number, estimado = false): ResumenDia => ({
  fecha, tipo: 'Llamadas', enVoices: 1000 + faltantes, guardados: 1000, faltantes, faltantesEsEstimado: estimado,
  fechaCalculo: '2026-12-15T02:00:00', calculadoPor: 'SISTEMA',
});

describe('calendario mensual', () => {
  const hoy = '2026-12-15';

  it('diciembre 2026 empieza en martes: un hueco el lunes y semanas de 7', () => {
    const s = semanas(2026, 12, hoy, []);
    expect(s[0][0]).toBeNull();
    expect(s[0][1]?.fecha).toBe('2026-12-01');
    expect(s.every(w => w.length === 7)).toBe(true);
    expect(s.flat().filter(Boolean).length).toBe(31);
  });

  it('estado de cada día: completo, faltan (con ~ si es estimado), sin calcular, hoy y futuro', () => {
    expect(celda('2026-12-10', hoy, r('2026-12-10', 0)).estado).toBe('completo');
    expect(celda('2026-12-11', hoy, r('2026-12-11', 17507))).toMatchObject({ estado: 'faltan', texto: 'Faltan 17,507' });
    expect(celda('2026-12-12', hoy, r('2026-12-12', 300, true)).texto).toBe('Faltan ~300');
    expect(celda('2026-12-09', hoy, r('2026-12-09', 0, true))).toMatchObject({ estado: 'sin-datos', texto: 'Sin datos' });
    expect(celda('2026-12-13', hoy, undefined).estado).toBe('sin-calcular');
    expect(celda('2026-12-15', hoy, undefined)).toMatchObject({ estado: 'hoy', texto: 'Webhook' });
    expect(celda('2026-12-16', hoy, undefined).estado).toBe('futuro');
  });

  it('resumen del mes: días con faltantes y total', () => {
    const s = semanas(2026, 12, hoy, [r('2026-12-01', 100), r('2026-12-02', 0), r('2026-12-03', 50, true)]);
    expect(resumenDelMes(s)).toMatchObject({ diasConFaltantes: 2, totalFaltantes: 150, hayEstimados: true, completos: 1, sinCalcular: 11 });
  });

  it('no deja ir a meses futuros, sí al anterior y cambia de año', () => {
    expect(moverMes(2026, 12, 1, hoy)).toBeNull();
    expect(moverMes(2026, 12, -1, hoy)).toEqual({ anio: 2026, mes: 11 });
    expect(moverMes(2026, 1, -1, hoy)).toEqual({ anio: 2025, mes: 12 });
    expect(moverMes(2026, 11, 1, hoy)).toEqual({ anio: 2026, mes: 12 });
  });

  it('número corto para el celular', () => {
    expect([corto(845), corto(1234), corto(17_569)]).toEqual(['845', '1.2k', '18k']);
  });
});
