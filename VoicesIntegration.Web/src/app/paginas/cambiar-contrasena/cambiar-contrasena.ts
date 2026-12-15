import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { LucideCheck, LucideCircle } from '@lucide/angular';
import { reglasContrasena } from '../../compartido/reglas-contrasena';
import { mensajeError } from '../../core/formato';
import { SesionService } from '../../core/sesion.service';

@Component({
  selector: 'app-cambiar-contrasena',
  imports: [FormsModule, LucideCheck, LucideCircle],
  styles: `
    .caja { max-width: 520px; width: 100%; }
    .caja form { display: flex; flex-direction: column; gap: 16px; }
    .ver { display: inline-flex; align-items: center; gap: 8px; font-size: 14px; cursor: pointer; }
    .ver input { accent-color: var(--c-primario); width: 16px; height: 16px; margin: 0; }
    .reglas { margin: 0; padding: 12px 14px; list-style: none; display: flex; flex-direction: column; gap: 6px; font-size: 13px;
      background: var(--c-fondo); border-radius: var(--radio); }
    .reglas li { display: flex; align-items: center; gap: 8px; color: var(--c-texto-2); }
    .reglas li.ok { color: var(--c-ok); }
    .reglas svg { flex: none; }
    .botones { display: flex; flex-wrap: wrap; gap: 8px; }
    @media (max-width: 520px) { .botones .btn { flex: 1 1 auto; } }`,
  template: `
    <div class="pagina">
      <header class="encabezado"><div>
        <h1>Cambiar mi contraseña</h1>
        <p>Al cambiarla se cierran tus otras sesiones abiertas.</p>
      </div></header>
      <section class="card caja">
        <div class="card-body">
          @if (sesion.usuario()?.debeCambiar) {
            <div class="alerta warn" role="status"><strong>Entraste con una contraseña temporal.</strong>
              <span>Para seguir, crea tu propia contraseña. Nadie más la conocerá.</span></div>
          }
          @if (error()) { <div class="alerta err" role="alert">{{ error() }}</div> }
          @if (listo()) { <div class="alerta ok" role="status">Contraseña cambiada.</div> }

          <form (ngSubmit)="guardar()" novalidate>
            <div class="field">
              <label for="actual">{{ sesion.usuario()?.debeCambiar ? 'Contraseña temporal' : 'Contraseña actual' }}</label>
              <input id="actual" name="actual" class="input" type="password" [(ngModel)]="actual" required maxlength="128" autocomplete="current-password">
            </div>
            <div class="field">
              <label for="nueva">Contraseña nueva</label>
              <input id="nueva" name="nueva" class="input" [type]="ver() ? 'text' : 'password'" [ngModel]="nueva()" (ngModelChange)="nueva.set($event)"
                     required maxlength="128" autocomplete="new-password">
            </div>
            <div class="field">
              <label for="confirmar">Repite la contraseña nueva</label>
              <input id="confirmar" name="confirmar" class="input" [type]="ver() ? 'text' : 'password'" [ngModel]="confirmar()" (ngModelChange)="confirmar.set($event)"
                     required maxlength="128" autocomplete="new-password">
            </div>
            <label class="ver"><input type="checkbox" [checked]="ver()" (change)="ver.set(!ver())">Mostrar contraseñas</label>
            <ul class="reglas" aria-label="Requisitos de la contraseña">
              @for (r of reglas(); track r.texto) {
                <li [class.ok]="r.ok">@if (r.ok) { <svg lucideCheck [size]="16" aria-hidden="true"></svg> } @else { <svg lucideCircle [size]="16" aria-hidden="true"></svg> }{{ r.texto }}<span class="sr-only">{{ r.ok ? ': cumple' : ': falta' }}</span></li>
              }
              <li [class.ok]="coinciden()">@if (coinciden()) { <svg lucideCheck [size]="16" aria-hidden="true"></svg> } @else { <svg lucideCircle [size]="16" aria-hidden="true"></svg> }Las dos contraseñas nuevas coinciden</li>
            </ul>
            <div class="botones">
              <button type="submit" class="btn btn-primary" [disabled]="enviando() || !valida() || !actual">{{ enviando() ? 'Guardando…' : 'Guardar contraseña' }}</button>
              @if (!sesion.usuario()?.debeCambiar) {
                <button type="button" class="btn btn-outline" (click)="router.navigateByUrl(sesion.inicio())">Cancelar</button>
              }
            </div>
          </form>
        </div>
      </section>
    </div>
  `,
})
export class CambiarContrasenaPage {
  protected readonly sesion = inject(SesionService);
  protected readonly router = inject(Router);

  protected actual = '';
  protected readonly nueva = signal('');
  protected readonly confirmar = signal('');
  protected readonly ver = signal(false);
  protected readonly enviando = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly listo = signal(false);

  protected readonly reglas = computed(() => reglasContrasena(this.nueva(), this.sesion.usuario()?.usuario ?? ''));
  protected readonly coinciden = computed(() => !!this.nueva() && this.nueva() === this.confirmar());
  protected readonly valida = computed(() => this.reglas().every(r => r.ok) && this.coinciden());

  protected async guardar(): Promise<void> {
    if (this.enviando() || !this.valida()) return;
    this.enviando.set(true);
    this.error.set(null);
    try {
      const eraTemporal = this.sesion.usuario()?.debeCambiar;
      await this.sesion.cambiarContrasena(this.actual, this.nueva());
      this.actual = ''; this.nueva.set(''); this.confirmar.set('');
      this.listo.set(true);
      if (eraTemporal) await this.router.navigateByUrl(this.sesion.inicio());
    } catch (e) {
      this.error.set(mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
