import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Salud } from './modelos';

// Estado del sistema (/health/detalle): lo muestra el encabezado y lo usa "Revisar día"
@Injectable({ providedIn: 'root' })
export class EstadoService {
  private readonly http = inject(HttpClient);
  readonly salud = signal<Salud | null>(null);

  async cargar(): Promise<Salud> {
    let s: Salud;
    try {
      s = await firstValueFrom(this.http.get<Salud>('/health/detalle'));
    } catch (e) {
      // Unhealthy llega con 503 pero trae el mismo JSON
      const cuerpo = e instanceof HttpErrorResponse ? (e.error as Salud | null) : null;
      if (e instanceof HttpErrorResponse && e.status === 401) throw e;
      s = cuerpo?.estado ? cuerpo : { estado: 'Unhealthy', revisiones: {} };
    }
    this.salud.set(s);
    return s;
  }
}
