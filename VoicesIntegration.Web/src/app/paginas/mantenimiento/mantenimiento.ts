import { Component, DestroyRef, inject, OnInit } from '@angular/core';
import { Router } from '@angular/router';
import { SesionService } from '../../core/sesion.service';

// La ven todos menos root mientras la pantalla está en mantenimiento. Revisa cada 30 s si ya terminó.
@Component({
  selector: 'app-mantenimiento',
  styleUrl: '../../compartido/acceso.css',
  template: `
    <div class="fondo">
      <section class="tarjeta centro" aria-labelledby="titulo">
        <div class="logo"><img src="/marca/uno-logo-color.png" alt="UNO Contact Solutions Bureau"></div>
        <div class="icono-grande" aria-hidden="true">
          <svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.8-3.8a6 6 0 0 1-7.9 7.9l-6.9 6.9a2.1 2.1 0 0 1-3-3l6.9-6.9a6 6 0 0 1 7.9-7.9z"/></svg>
        </div>
        <h1 id="titulo">Estamos en mantenimiento</h1>
        <p class="sub">{{ sesion.mantenimiento().mensaje || 'Estamos actualizando el sistema. Intenta en otro momento.' }}</p>
        <p class="ayuda">Las llamadas y mensajes que manda Voices se siguen guardando normal.<br>Esta página se revisa sola cada 30 segundos.</p>
        <button type="button" class="btn btn-outline btn-block" (click)="revisar()">Revisar ahora</button>
        @if (sesion.autenticado()) { <button type="button" class="link-btn" (click)="salir()">Salir</button> }
        @else { <button type="button" class="link-btn" (click)="irLogin()">Entrar como root</button> }
      </section>
    </div>
  `,
})
export class MantenimientoPage implements OnInit {
  protected readonly sesion = inject(SesionService);
  private readonly router = inject(Router);

  constructor() {
    const t = setInterval(() => void this.revisar(), 30000);
    inject(DestroyRef).onDestroy(() => clearInterval(t));
  }

  ngOnInit(): void { void this.revisar(); }

  protected async revisar(): Promise<void> {
    try {
      const s = await this.sesion.cargar();
      if (!s.mantenimiento.activo || s.usuario?.rol === 'ROOT')
        await this.router.navigateByUrl(s.autenticado ? this.sesion.inicio() : '/login');
    } catch { /* sin servidor: se queda aquí */ }
  }

  protected async salir(): Promise<void> { await this.sesion.logout(); }

  protected async irLogin(): Promise<void> { await this.router.navigate(['/login'], { queryParams: { root: 1 } }); }
}

// Entró pero no tiene ninguna página permitida
@Component({
  selector: 'app-sin-acceso',
  template: `
    <div class="page-head"><div class="wrap"><h1>Sin páginas asignadas</h1>
      <p>Tu usuario no tiene ninguna página permitida. Pide a un administrador que te dé acceso.</p></div></div>
  `,
})
export class SinAccesoPage {}
