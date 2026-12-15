import { Component, computed, DestroyRef, HostListener, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatMenuModule } from '@angular/material/menu';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import {
  LucideChevronsUpDown, LucideKeyRound, LucideLogOut, LucideMenu, LucidePanelLeftClose, LucidePanelLeftOpen, LucideRotateCcw,
  LucideScrollText, LucideUsers, LucideX,
} from '@lucide/angular';
import { filter } from 'rxjs';
import { EstadoService } from '../core/estado.service';
import { fmt, fmtFecha, iniciales } from '../core/formato';
import { InactividadService } from '../core/inactividad.service';
import { SesionService } from '../core/sesion.service';

const NIVEL: Record<string, string> = { Healthy: 'healthy', Degraded: 'degraded', Unhealthy: 'unhealthy' };
const NIVEL_TXT: Record<string, string> = { Healthy: 'Operando', Degraded: 'Con retraso', Unhealthy: 'Con problemas' };
const WEBHOOK_TXT: Record<string, string> = { healthy: 'Webhook activo', degraded: 'Webhook con retraso', unhealthy: 'Webhook con problemas' };
const SERVICIOS: Record<string, string> = { database: 'Base de datos', inbox: 'Bandeja de avisos' };
const DATOS: Record<string, string> = { pendientes: 'Pendientes', rechazados: 'Rechazados', disco_libre_mb: 'Disco libre', pendiente_mas_viejo_utc: 'Pendiente más antiguo' };
const ROLES: Record<string, string> = { ROOT: 'Root · emergencias', ADMIN: 'Administrador', OPERADOR: 'Operador', CONSULTA: 'Consulta' };

const CLAVE_COMPACTO = 'voices.menu-compacto';
function leerCompacto(): boolean {
  try { return localStorage.getItem(CLAVE_COMPACTO) === '1'; } catch { return false; }
}

// Barra lateral (menú, estado del webhook, usuario). Las páginas van dentro.
@Component({
  selector: 'app-shell',
  imports: [
    RouterOutlet, RouterLink, RouterLinkActive, MatMenuModule,
    LucideMenu, LucideX, LucideRotateCcw, LucideUsers, LucideScrollText, LucideChevronsUpDown, LucideKeyRound, LucideLogOut,
    LucidePanelLeftClose, LucidePanelLeftOpen,
  ],
  host: { '[class.compacto]': 'compacto()' },
  templateUrl: './shell.html',
  styleUrl: './shell.scss',
})
export class Shell implements OnInit {
  protected readonly sesion = inject(SesionService);
  protected readonly estado = inject(EstadoService);
  protected readonly inactividad = inject(InactividadService);
  private readonly router = inject(Router);

  protected readonly panelAbierto = signal(false);
  protected readonly menuMovil = signal(false);
  // Escritorio: menú contraído a solo íconos. Se recuerda en este navegador.
  protected readonly compacto = signal(leerCompacto());
  protected readonly anio = new Date().getFullYear();
  protected readonly rolTexto = computed(() => ROLES[this.sesion.rol() ?? ''] ?? '');
  protected readonly iniciales = computed(() => iniciales(this.sesion.usuario()?.nombre));

  protected alternarCompacto(): void {
    const v = !this.compacto();
    this.compacto.set(v);
    try { localStorage.setItem(CLAVE_COMPACTO, v ? '1' : '0'); } catch { /* sin almacenamiento: solo dura la sesión */ }
  }

  protected readonly nivel = computed(() => {
    const s = this.estado.salud();
    return s ? (NIVEL[s.estado] ?? 'unhealthy') : '';
  });
  protected readonly nivelTexto = computed(() => {
    const s = this.estado.salud();
    return s ? (NIVEL_TXT[s.estado] ?? s.estado) : '…';
  });
  protected readonly textoWebhook = computed(() => WEBHOOK_TXT[this.nivel()] ?? 'Revisando webhook…');
  protected readonly servicios = computed(() => Object.entries(this.estado.salud()?.revisiones ?? {}).map(([k, s]) => ({
    nombre: SERVICIOS[k] ?? k,
    nivel: NIVEL[s.estado] ?? 'unhealthy',
    estado: NIVEL_TXT[s.estado] ?? s.estado,
    mensaje: s.mensaje || 'Sin incidencias',
    datos: Object.entries(s.datos ?? {}).map(([dk, dv]) => ({
      etiqueta: DATOS[dk] ?? dk,
      valor: dk === 'disco_libre_mb' ? (Number(dv) / 1024).toLocaleString('es-MX', { maximumFractionDigits: 1 }) + ' GB'
        : dk.endsWith('_utc') ? fmtFecha(String(dv)) : typeof dv === 'number' ? fmt(dv) : String(dv ?? ''),
      malo: dk === 'rechazados' && Number(dv) > 0,
    })),
  })));

  constructor() {
    const destroy = inject(DestroyRef);
    const t = setInterval(() => void this.estado.cargar().catch(() => undefined), 60000);
    destroy.onDestroy(() => clearInterval(t));
    this.inactividad.iniciar(destroy);

    // Auditoría: cada página que abre. En celular, el menú se cierra al cambiar de página.
    this.registrarVista(this.router.url);
    this.router.events.pipe(filter(e => e instanceof NavigationEnd), takeUntilDestroyed())
      .subscribe(e => { this.menuMovil.set(false); this.registrarVista((e as NavigationEnd).urlAfterRedirects); });
  }

  private ultimaVista = '';
  private registrarVista(url: string): void {
    const pagina = url.split(/[?#]/)[0].replace(/^\//, '').split('/')[0];
    if (!pagina || pagina === this.ultimaVista) return;
    this.ultimaVista = pagina;
    this.sesion.vista(pagina);
  }

  ngOnInit(): void {
    if (this.sesion.usuario()?.debeCambiar) return;
    void this.estado.cargar().then(s => {
      if (s.estado !== 'Healthy' && sessionStorage.getItem('unoStatusSeen') !== '1') this.panelAbierto.set(true);
    }).catch(() => undefined);
  }

  protected alternarPanel(abrir?: boolean): void {
    const v = abrir ?? !this.panelAbierto();
    this.panelAbierto.set(v);
    if (v) this.menuMovil.set(false);
    if (!v) try { sessionStorage.setItem('unoStatusSeen', '1'); } catch { /* nada */ }
  }

  protected async salir(): Promise<void> {
    await this.sesion.logout();
    await this.router.navigate(['/login']);
  }

  @HostListener('document:keydown.escape')
  protected cerrarMenus(): void { this.menuMovil.set(false); }
}
