import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { LucideEye, LucideEyeOff } from '@lucide/angular';
import { mensajeError } from '../../core/formato';
import { SesionService } from '../../core/sesion.service';

// Mismo texto si el usuario no existe, la contraseña está mal, está bloqueado o desactivado: no se dice cuál falló
export const ERROR_LOGIN = 'Usuario o contraseña incorrectos.';

export function mensajeLogin(e: unknown): string {
  if (e instanceof HttpErrorResponse) {
    if (e.status === 401 || e.status === 403) return ERROR_LOGIN;
    if (e.status === 429) return 'Demasiados intentos desde este equipo. Espera un minuto e intenta de nuevo.';
  }
  return mensajeError(e);   // sin conexión, mantenimiento (503), error del servidor
}

@Component({
  selector: 'app-login',
  imports: [FormsModule, LucideEye, LucideEyeOff],
  templateUrl: './login.html',
  styleUrl: '../../compartido/acceso.scss',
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
      this.error.set(mensajeLogin(e));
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
