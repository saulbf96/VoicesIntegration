import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API, CargaService } from './carga.service';

describe('CargaService: subida en segundo plano', () => {
  let carga: CargaService;
  let http: HttpTestingController;
  const archivo = new File(['identifier\n1\n'], 'reporte.csv');

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    carga = TestBed.inject(CargaService);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => { carga.salir(); http.verify(); });

  it('salir de la página no corta la subida ni consulta el avance fuera de ella', async () => {
    carga.entrar();
    const fin = carga.subir(archivo, 'blaster');
    const req = http.expectOne(API.lista);
    carga.salir();
    expect(req.cancelled).toBe(false);
    expect(carga.subiendo()).toBe(true);
    req.flush({ jobId: 'job-1' });
    expect(await fin).toBe('job-1');
    expect(carga.subiendo()).toBe(false);
    http.expectNone(API.job('job-1'));
  });

  it('en la página, al terminar de subir sigue el avance de la carga', async () => {
    carga.entrar();
    const fin = carga.subir(archivo, 'blaster');
    http.expectOne(API.lista).flush({ jobId: 'job-1' });
    await fin;
    http.expectOne(API.job('job-1'));
  });

  it('no deja subir dos archivos a la vez', async () => {
    const primera = carga.subir(archivo, 'blaster');
    const req = http.expectOne(API.lista);
    await expect(carga.subir(archivo, 'sms')).rejects.toThrow('Ya se está subiendo');
    req.flush({ jobId: 'job-1' });
    await primera;
  });

  it('si falla deja el error a la vista; cancelar no es un error', async () => {
    const falla = carga.subir(archivo, 'blaster');
    http.expectOne(API.lista).flush({ title: 'Error' }, { status: 500, statusText: 'Error' });
    await expect(falla).rejects.toBeTruthy();
    expect(carga.errorSubida()).toBeTruthy();

    const cancelada = carga.subir(archivo, 'blaster');
    http.expectOne(API.lista);
    carga.cancelarSubida();
    await expect(cancelada).rejects.toThrow('Subida cancelada.');
    expect(carga.errorSubida()).toBeNull();
    expect(carga.subiendo()).toBe(false);
  });
});
