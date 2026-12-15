import { Component, DestroyRef, inject, OnInit } from '@angular/core';
import { Router } from '@angular/router';
import { LucideWrench } from '@lucide/angular';
import { SesionService } from '../../core/sesion.service';

// La ven todos menos root mientras la pantalla está en mantenimiento. Revisa cada 30 s si ya terminó.
@Component({
  selector: 'app-mantenimiento',
  imports: [LucideWrench],
  styleUrl: '../../compartido/acceso.scss',
  template: `
    <div class="acceso">
      <div class="lado-form">
        <section class="contenido" aria-labelledby="titulo">
          <img class="logo-movil" src="/marca/uno-logo-color.png" alt="UNO Contact Solutions Bureau">
          <div class="icono-grande" aria-hidden="true"><svg lucideWrench [size]="26"></svg></div>
          <h1 id="titulo">Estamos en mantenimiento</h1>
          <p class="sub">{{ sesion.mantenimiento().mensaje || 'Estamos actualizando el sistema. Intenta en otro momento.' }}</p>
          <p class="ayuda">Las llamadas y mensajes que manda Voices se siguen guardando normal. Esta página se revisa sola cada 30 segundos.</p>
          <div class="acciones">
            <button type="button" class="btn btn-outline btn-block" (click)="revisar()">Revisar ahora</button>
            @if (sesion.autenticado()) { <button type="button" class="link-btn" (click)="salir()">Salir</button> }
            @else { <button type="button" class="link-btn" (click)="irLogin()">Entrar como root</button> }
          </div>
        </section>
        <p class="pie">© {{ anio }} UNO Contact Solutions Bureau</p>
      </div>
      <aside class="lado-marca" aria-hidden="true">
        <img src="/marca/uno-logo-blanco.png" alt="">
        <p>Voices · Herramientas de Operaciones</p>
      </aside>
    </div>
  `,
})
export class MantenimientoPage implements OnInit {
  protected readonly sesion = inject(SesionService);
  protected readonly anio = new Date().getFullYear();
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
    <div class="pagina"><header class="encabezado"><div><h1>Sin páginas asignadas</h1>
      <p>Tu usuario no tiene ninguna página permitida. Pide a un administrador que te dé acceso.</p></div></header></div>
  `,
})
export class SinAccesoPage {}
