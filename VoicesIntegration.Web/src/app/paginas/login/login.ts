import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { mensajeError } from '../../core/formato';
import { SesionService } from '../../core/sesion.service';

@Component({
  selector: 'app-login',
  imports: [FormsModule],
  styleUrl: '../../compartido/acceso.css',
  template: `
    <div class="fondo">
      <section class="tarjeta" aria-labelledby="titulo">
        <div class="logo"><img src="/marca/uno-logo-color.png" alt="UNO Contact Solutions Bureau"></div>
        <h1 id="titulo">Entrar</h1>
        <p class="sub">Recuperación de llamadas y mensajes de Voices</p>

        @if (sesion.aviso(); as a) { <div class="alerta info" role="status">{{ a }}</div> }
        @if (error()) { <div class="alerta err" role="alert">{{ error() }}</div> }
        @if (sesion.mantenimiento().activo) {
          <div class="alerta warn" role="status">
            <strong>En mantenimiento</strong>
            <span>{{ sesion.mantenimiento().mensaje }} Solo root puede entrar por ahora.</span>
          </div>
        }

        <form (ngSubmit)="entrar()" #f="ngForm" novalidate>
          <div class="field">
            <label for="usuario">Usuario</label>
            <input id="usuario" name="usuario" class="input" [(ngModel)]="usuario" required maxlength="50"
                   autocomplete="username" autocapitalize="none" spellcheck="false" autofocus>
          </div>
          <div class="field">
            <label for="contrasena">Contraseña</label>
            <div class="pass">
              <input id="contrasena" name="contrasena" class="input" [type]="ver() ? 'text' : 'password'" [(ngModel)]="contrasena"
                     required maxlength="128" autocomplete="current-password">
              <button type="button" (click)="ver.set(!ver())" [attr.aria-pressed]="ver()">{{ ver() ? 'Ocultar' : 'Mostrar' }}</button>
            </div>
          </div>
          <button type="submit" class="btn btn-primary btn-block" [disabled]="enviando() || !usuario.trim() || !contrasena">
            @if (enviando()) { <span class="spinner sm" aria-hidden="true"></span> Entrando... } @else { Entrar }
          </button>
        </form>
        <p class="ayuda">¿Olvidaste tu contraseña o se bloqueó tu usuario?<br>Pide a un administrador que la restablezca.</p>
      </section>
    </div>
    <div class="pie">© {{ anio }} UNO Contact Solutions Bureau · Acceso solo para personal autorizado. Todo queda registrado.</div>
  `,
})
export class LoginPage {
  protected readonly sesion = inject(SesionService);
  private readonly router = inject(Router);

  readonly volver = input<string>();
  protected usuario = '';
  protected contrasena = '';
  protected readonly ver = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly anio = new Date().getFullYear();

  protected async entrar(): Promise<void> {
    if (this.enviando()) return;
    this.enviando.set(true);
    this.error.set(null);
    try {
      const s = await this.sesion.login(this.usuario.trim(), this.contrasena);
      this.sesion.aviso.set(null);
      this.contrasena = '';
      const destino = s.usuario?.debeCambiar ? '/cambiar-contrasena' : this.destinoSeguro() ?? this.sesion.inicio();
      await this.router.navigateByUrl(destino);
    } catch (e) {
      this.error.set(mensajeError(e));
      void this.sesion.cargar().catch(() => undefined);   // el token anti-CSRF y el mantenimiento al día
      this.contrasena = '';
    } finally {
      this.enviando.set(false);
    }
  }

  // Solo rutas internas (evita redirigir a otro sitio con ?volver=https://...)
  private destinoSeguro(): string | null {
    const v = this.volver();
    return v && v.startsWith('/') && !v.startsWith('//') && !v.startsWith('/\\') && !v.startsWith('/login') && !v.startsWith('/mantenimiento') ? v : null;
  }
}
