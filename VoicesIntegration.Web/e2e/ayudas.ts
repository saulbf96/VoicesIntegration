import { expect, Page, TestInfo } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import { join } from 'node:path';

export const CAPTURAS = join(__dirname, '..', '..', 'docs', 'capturas');
mkdirSync(CAPTURAS, { recursive: true });

// Errores de consola y de página durante la prueba (los 401 del login con datos malos se esperan)
export function vigilarConsola(page: Page): string[] {
  const errores: string[] = [];
  page.on('console', m => { if (m.type() === 'error' && !/status of 401/.test(m.text())) errores.push(m.text()); });
  page.on('pageerror', e => errores.push(e.message));
  return errores;
}

export async function entrar(page: Page): Promise<void> {
  const usuario = process.env['VOICES_USUARIO'], clave = process.env['VOICES_CLAVE'];
  if (!usuario || !clave) throw new Error('Define VOICES_USUARIO y VOICES_CLAVE para las pruebas de pantalla.');
  await page.goto('/login');
  await page.fill('#usuario', usuario);
  await page.fill('#contrasena', clave);
  await Promise.all([page.waitForURL(u => !u.pathname.startsWith('/login')), page.click('button[type=submit]')]);
}

// Captura + sin desborde horizontal + contraste mínimo 4.5:1 (3:1 en texto grande)
export async function revisar(page: Page, info: TestInfo, nombre: string): Promise<void> {
  await page.waitForLoadState('networkidle');
  await page.waitForTimeout(300);
  await page.screenshot({ path: join(CAPTURAS, `${nombre}-${info.project.name}.png`), fullPage: true, animations: 'disabled' });

  const ancho = await page.evaluate(() => ({ doc: document.documentElement.scrollWidth, ventana: window.innerWidth }));
  expect(ancho.doc, `${nombre}: la página se desborda a lo ancho`).toBeLessThanOrEqual(ancho.ventana);

  const malos = await page.evaluate(contrasteBajo);
  expect(malos, `${nombre}: textos con contraste bajo`).toEqual([]);
}

// Corre en el navegador: textos visibles cuyo contraste con su fondo real es menor al mínimo
function contrasteBajo(): string[] {
  const rgb = (c: string) => (c.match(/[\d.]+/g) ?? []).map(Number);
  const lum = ([r, g, b]: number[]) => {
    const f = (v: number) => { v /= 255; return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
    return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
  };
  const fondo = (el: Element | null): number[] => {
    for (; el; el = el.parentElement) {
      const c = rgb(getComputedStyle(el).backgroundColor);
      if (c.length >= 3 && (c[3] ?? 1) > 0.5) return c;
    }
    return [255, 255, 255];
  };
  const r: string[] = [];
  const andar = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  const vistos = new Set<Element>();
  for (let n = andar.nextNode(); n; n = andar.nextNode()) {
    const el = n.parentElement;
    if (!el || vistos.has(el) || !n.textContent?.trim()) continue;
    vistos.add(el);
    const s = getComputedStyle(el);
    const caja = el.getBoundingClientRect();
    if (s.visibility === 'hidden' || s.display === 'none' || caja.width === 0 || caja.height === 0) continue;
    if (el.closest('[disabled], [aria-disabled="true"], .mat-mdc-form-field-disabled, .mdc-button:disabled, [aria-hidden="true"], .lado-marca')) continue;
    if (el.closest('.mat-mdc-form-field') && el.matches('.mat-mdc-floating-label, mat-label, input::placeholder')) continue;
    let opacidad = 1;
    for (let e: Element | null = el; e; e = e.parentElement) opacidad *= Number(getComputedStyle(e).opacity);
    if (opacidad < 0.99) continue;
    const t = rgb(s.color), f = fondo(el);
    const [a, b] = [lum(t), lum(f)].sort((x, y) => y - x);
    const ratio = (a + 0.05) / (b + 0.05);
    const tam = parseFloat(s.fontSize), peso = Number(s.fontWeight);
    const grande = tam >= 24 || (tam >= 18.66 && peso >= 700);
    if (ratio < (grande ? 3 : 4.5)) r.push(`${n.textContent.trim().slice(0, 40)} → ${ratio.toFixed(2)}:1 (${s.color} sobre rgb(${f.join(',')}))`);
  }
  return r;
}

// El elemento con foco se ve (contorno o sombra)
export async function focoVisible(page: Page): Promise<boolean> {
  return page.evaluate(() => {
    const el = document.activeElement as HTMLElement | null;
    if (!el || el === document.body) return false;
    const s = getComputedStyle(el);
    return (s.outlineStyle !== 'none' && parseFloat(s.outlineWidth) > 0) || s.boxShadow !== 'none';
  });
}

// ---------- Datos simulados (no se toca la base) ----------
const iso = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
const canal = (c: 'BLASTER' | 'SMS', estado: string, faltan = 0, estimado = false) => ({
  canal: c, estado, guardados: c === 'BLASTER' ? 182_450 : 41_200, faltan, faltanEsEstimado: estimado, enVoices: 0, minutosSinServicio: faltan ? 42 : 0,
  cortes: faltan ? [{ desde: '2026-01-01T10:12:00', hasta: '2026-01-01T10:54:00', minutos: 42, estado }] : [],
});

export function faltantesSimulados(): unknown {
  const hoy = new Date();
  const dias = Array.from({ length: 14 }, (_, i) => {
    const f = new Date(hoy.getFullYear(), hoy.getMonth(), hoy.getDate() - i);
    let canales = [canal('BLASTER', 'COMPLETO'), canal('SMS', 'COMPLETO')];
    if (i === 0) canales = [canal('BLASTER', 'HOY'), canal('SMS', 'HOY')];
    if (i === 1) canales = [canal('BLASTER', 'FALTA_SUBIR', 3_120, true), canal('SMS', 'COMPLETO')];
    if (i === 3) canales = [canal('BLASTER', 'COMPLETO'), canal('SMS', 'FALTA_INSERTAR', 1_234)];
    if (i === 5) canales = [canal('BLASTER', 'FALTA_SUBIR', 845, true), canal('SMS', 'FALTA_SUBIR', 96, true)];
    const totalFaltan = canales.reduce((s, c) => s + c.faltan, 0);
    return { fecha: iso(f), hoy: i === 0, conFaltantes: i !== 0 && canales.some(c => c.estado !== 'COMPLETO'), totalFaltan, canales };
  });
  return { generado: new Date().toISOString(), bandejaPendientes: 0, dias };
}

// Resumen de un mes (tabla ResumenDiarioVoices) con faltantes cada 5 días, algunos sin calcular y el resto completos
export function resumenSimulado(url: string): unknown {
  const q = new URL(url).searchParams;
  const anio = +q.get('anio')!, mes = +q.get('mes')!, tipo = q.get('tipo') ?? 'Llamadas';
  const hoy = iso(new Date());
  const total = new Date(anio, mes, 0).getDate();
  const dias = [];
  for (let d = 1; d <= total; d++) {
    const fecha = iso(new Date(anio, mes - 1, d));
    if (fecha >= hoy || d % 9 === 4) continue;   // hoy/futuro y "sin calcular"
    const faltantes = d % 5 === 2 ? (tipo === 'SMS' ? 96 * d : 17_507 + d * 31) : 0;
    dias.push({ fecha, tipo, enVoices: 150_000 + faltantes, guardados: 150_000, faltantes, faltantesEsEstimado: faltantes > 0 && d % 2 === 0,
      fechaCalculo: `${hoy}T02:00:00`, calculadoPor: 'SISTEMA' });
  }
  const con = dias.filter(x => x.faltantes > 0);
  const h = new Date(); h.setDate(h.getDate() - 90);
  return { anio, mes, tipo, hoy, historiaDesde: iso(h), diasConFaltantes: con.length, totalFaltantes: con.reduce((s, x) => s + x.faltantes, 0), dias };
}

export const JOB_PRUEBA = '00000000-0000-0000-0000-0000000000e2';

export async function simularRecuperacion(page: Page): Promise<void> {
  await page.route('**/api/reportes/faltantes**', r => r.fulfill({ json: faltantesSimulados() }));
  await page.route('**/api/resumen/mes**', r => r.fulfill({ json: resumenSimulado(r.request().url()) }));
  await page.route('**/api/resumen/recalcular', r => {
    const b = r.request().postDataJSON() as { fecha: string; tipo: string };
    return r.fulfill({ json: { fecha: b.fecha, tipo: b.tipo, enVoices: 150_000, guardados: 150_000, faltantes: 0, faltantesEsEstimado: false, fechaCalculo: new Date().toISOString(), calculadoPor: 'root' } });
  });
  await page.route('**/api/recuperacion/', r => r.request().method() === 'POST'
    ? r.fulfill({ status: 202, json: { jobId: JOB_PRUEBA } }) : r.continue());
  await page.route(`**/api/recuperacion/${JOB_PRUEBA}`, r => r.fulfill({
    json: {
      jobId: JOB_PRUEBA, archivo: 'reporte-blaster-prueba.csv', tamanoBytes: 1_048_576, usuario: 'prueba', estado: 'REVISADO',
      filasLeidas: 182_450, filasSinMarcar: 120, yaExistian: 179_210, faltantes: 3_120, insertadas: null, aNumActualizados: null,
      desde: new Date(Date.now() - 864e5).toISOString(), hasta: new Date(Date.now() - 864e5).toISOString(), mensaje: null,
      fechaSubida: new Date().toISOString(), fechaActualizacion: new Date().toISOString(), canal: 'BLASTER', omitidas: 0, corte: null,
    },
  }));
}
