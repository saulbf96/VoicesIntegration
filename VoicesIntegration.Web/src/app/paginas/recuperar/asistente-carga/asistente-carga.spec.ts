import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { provideNativeDateAdapter } from '@angular/material/core';
import { CargaService } from '../carga.service';
import { AsistenteCarga, DatosAsistente } from './asistente-carga';

const hoy = new Date();
const iso = (i: number) => { const f = new Date(hoy.getFullYear(), hoy.getMonth(), hoy.getDate() - i); return `${f.getFullYear()}-${String(f.getMonth() + 1).padStart(2, '0')}-${String(f.getDate()).padStart(2, '0')}`; };

describe('AsistenteCarga', () => {
  let fixture: ComponentFixture<AsistenteCarga>;
  let el: HTMLElement;
  let subir: ReturnType<typeof vi.fn>;
  let resumenMes: ReturnType<typeof vi.fn>;

  async function crear(datos: Partial<DatosAsistente> = {}) {
    subir = vi.fn().mockResolvedValue('job-1');
    resumenMes = vi.fn().mockResolvedValue({ dias: [] });
    await TestBed.configureTestingModule({
      imports: [AsistenteCarga],
      providers: [
        { provide: MAT_DIALOG_DATA, useValue: { dias: [], ...datos } },
        { provide: MatDialogRef, useValue: { close: vi.fn(), disableClose: false } },
        provideNativeDateAdapter(),
        { provide: CargaService, useValue: { job: signal(null), subida: signal({ hechos: 0, total: 0 }), subir, cancelarSubida: vi.fn(), errorSubida: signal(null), resumenMes } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(AsistenteCarga);
    el = fixture.nativeElement;
    await fixture.whenStable();
  }

  const pasoActivo = () => el.querySelector<HTMLElement>('.mat-step-header[aria-selected="true"] .mat-step-label')?.textContent?.trim();
  const siguienteVisible = () => Array.from(el.querySelectorAll<HTMLButtonElement>('button'))
    .filter(b => b.textContent?.trim() === 'Siguiente' && b.closest('[role="tabpanel"]')?.getAttribute('aria-expanded') !== 'false')[0];
  const clicHeader = async (n: number) => { el.querySelectorAll<HTMLElement>('.mat-step-header')[n].click(); await fixture.whenStable(); };

  it('sin tipo, "Siguiente" está deshabilitado y no deja saltar a otro paso', async () => {
    await crear();
    expect(pasoActivo()).toBe('Tipo');
    expect(siguienteVisible().disabled).toBe(true);
    await clicHeader(1);
    expect(pasoActivo()).toBe('Tipo');
    await clicHeader(3);
    expect(pasoActivo()).toBe('Tipo');
  });

  it('elegir el tipo pasa al día; sin día no deja seguir y hoy no se puede elegir', async () => {
    await crear();
    el.querySelector<HTMLButtonElement>('button[role="radio"]')!.click();   // Llamadas
    await new Promise(r => setTimeout(r));
    await fixture.whenStable();
    expect(pasoActivo()).toBe('Día');
    expect(fixture.componentInstance.paso2()).toBe(false);
    const hoyBtn = el.querySelector<HTMLButtonElement>('.dias button')!;
    expect(hoyBtn.disabled).toBe(true);
    await clicHeader(2);
    expect(pasoActivo()).toBe('Día');
  });

  it('con un archivo no válido no deja llegar a confirmar ni subir', async () => {
    await crear({ tipo: 'blaster', dia: iso(1) });
    const c = fixture.componentInstance;
    expect(c.paso1()).toBe(true);
    expect(c.paso2()).toBe(true);
    c.archivo.set(new File(['x'], 'reporte.pdf'));
    await fixture.whenStable();
    expect(c.paso3()).toBe(false);
    await clicHeader(3);
    expect(pasoActivo()).not.toBe('Confirmar');
    await c.subir();
    expect(subir).not.toHaveBeenCalled();
  });

  it('con tipo, día y archivo válido sube el reporte', async () => {
    await crear({ tipo: 'sms', dia: iso(2) });
    const c = fixture.componentInstance;
    c.archivo.set(new File(['id\n1\n'], 'reporte-sms.zip'));
    await fixture.whenStable();
    expect(c.paso3()).toBe(true);
    await c.subir();
    expect(subir).toHaveBeenCalledWith(expect.any(File), 'sms');
  });

  it('un día preelegido que es hoy no se toma', async () => {
    await crear({ tipo: 'blaster', dia: iso(0) });
    expect(fixture.componentInstance.paso2()).toBe(false);
  });
  it('un día de hace más de 7 (desde el calendario) abre "Elegir otra fecha" con ese día y deja avanzar', async () => {
    await crear({ tipo: 'blaster', dia: iso(20) });
    const c = fixture.componentInstance;
    expect(c.rango()).toEqual({ desde: iso(20), hasta: iso(20) });
    expect(c.paso2()).toBe(true);
    expect(resumenMes).toHaveBeenCalled();
    await clicHeader(1);
    expect(el.querySelector('.otra')).not.toBeNull();
    expect(el.textContent).toContain('Rango de días');
  });

  it('"Elegir otra fecha" no deja pasar un rango de más de 7 días', async () => {
    await crear({ tipo: 'blaster' });
    const c = fixture.componentInstance;
    c.rango.set({ desde: iso(20), hasta: iso(12) });   // 9 días
    expect(c.paso2()).toBe(false);
    c.rango.set({ desde: iso(20), hasta: iso(14) });   // 7 días
    expect(c.paso2()).toBe(true);
  });
});
