import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { reglasContrasena } from '../../compartido/reglas-contrasena';
import { mensajeError } from '../../core/formato';
import { SesionService } from '../../core/sesion.service';

@Component({
  selector: 'app-cambiar-contrasena',
  imports: [FormsModule],
  styles: `.caja{max-width:520px;width:100%;margin:0 auto}
    .reglas{margin:0;padding:0;list-style:none;display:flex;flex-direction:column;gap:4px;font-size:13px}
    .reglas li{color:var(--muted)}.reglas li.ok{color:var(--ok)}
    .reglas li::before{content:'○ '}.reglas li.ok::before{content:'✓ '}`,
  template: `
    <div class="page-head"><div class="wrap">
      <h1>Cambiar mi contraseña</h1>
      <p>Al cambiarla se cierran tus otras sesiones abiertas.</p>
    </div></div>
    <main class="wrap">
      <section class="card caja">
        <div class="card-body">
          @if (sesion.usuario()?.debeCambiar) {
            <div class="alerta warn" role="status"><strong>Entraste con una contraseña temporal.</strong>
              <span>Para seguir, crea tu propia contraseña. Nadie más la conocerá.</span></div>
          }
          @if (error()) { <div class="alerta err" role="alert">{{ error() }}</div> }
          @if (listo()) { <div class="alerta ok" role="status">Contraseña cambiada.</div> }

          <form class="stack" (ngSubmit)="guardar()" novalidate>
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
            <label class="row small"><input type="checkbox" [checked]="ver()" (change)="ver.set(!ver())"> Mostrar contraseñas</label>
            <ul class="reglas" aria-label="Requisitos">
              @for (r of reglas(); track r.texto) { <li [class.ok]="r.ok">{{ r.texto }}</li> }
              <li [class.ok]="coinciden()">Las dos contraseñas nuevas coinciden</li>
            </ul>
            <div class="row">
              <button type="submit" class="btn btn-primary" [disabled]="enviando() || !valida() || !actual">Guardar contraseña</button>
              @if (!sesion.usuario()?.debeCambiar) {
                <button type="button" class="btn btn-ghost" (click)="router.navigateByUrl(sesion.inicio())">Cancelar</button>
              }
            </div>
          </form>
        </div>
      </section>
    </main>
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
