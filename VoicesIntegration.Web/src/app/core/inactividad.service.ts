import { DestroyRef, inject, Injectable, NgZone, signal } from '@angular/core';
import { Router } from '@angular/router';
import { SesionService } from './sesion.service';

const CLAVE = 'voices_ultima_actividad';
const EVENTOS = ['pointerdown', 'pointermove', 'keydown', 'wheel', 'scroll', 'touchstart'];

// Cierra la sesión tras N minutos sin tocar la pantalla (mouse, teclado, scroll, touch).
// Un minuto antes avisa con cuenta regresiva. Comparte la última actividad entre pestañas (localStorage).
@Injectable({ providedIn: 'root' })
export class InactividadService {
  private readonly sesion = inject(SesionService);
  private readonly router = inject(Router);
  private readonly zona = inject(NgZone);

  readonly segundosRestantes = signal<number | null>(null);   // != null: se muestra el aviso
  private ultima = Date.now();
  private timer: ReturnType<typeof setInterval> | undefined;
  private cerrando = false;
  private readonly marcar = () => {
    const ahora = Date.now();
    if (ahora - this.ultima < 1000) return;
    this.ultima = ahora;
    try { localStorage.setItem(CLAVE, String(ahora)); } catch { /* sin storage */ }
  };

  iniciar(destroy: DestroyRef): void {
    this.cerrando = false;
    this.ultima = Date.now();
    try { localStorage.setItem(CLAVE, String(this.ultima)); } catch { /* nada */ }
    EVENTOS.forEach(e => window.addEventListener(e, this.marcar, { passive: true, capture: true }));
    this.timer = setInterval(() => this.revisar(), 1000);
    destroy.onDestroy(() => this.detener());
  }

  seguir(): void { this.marcar(); this.ultima = Date.now(); this.segundosRestantes.set(null); }

  private detener(): void {
    EVENTOS.forEach(e => window.removeEventListener(e, this.marcar, { capture: true }));
    clearInterval(this.timer);
    this.segundosRestantes.set(null);
  }

  private revisar(): void {
    let ultima = this.ultima;
    try { ultima = Math.max(ultima, Number(localStorage.getItem(CLAVE) ?? 0)); } catch { /* nada */ }
    const limite = this.sesion.minutosInactividad() * 60_000;
    const resta = Math.ceil((ultima + limite - Date.now()) / 1000);
    if (resta <= 0) { void this.cerrar(); return; }
    this.segundosRestantes.set(resta <= 60 ? resta : null);
  }

  private async cerrar(): Promise<void> {
    if (this.cerrando) return;
    this.cerrando = true;
    this.detener();
    const min = this.sesion.minutosInactividad();
    await this.sesion.logout('inactividad');
    this.sesion.aviso.set(`Tu sesión se cerró por ${min} minutos sin usar la pantalla. Vuelve a entrar.`);
    await this.zona.run(() => this.router.navigate(['/login']));
  }
}
