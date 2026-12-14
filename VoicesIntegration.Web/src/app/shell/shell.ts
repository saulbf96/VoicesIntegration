import { Component, computed, DestroyRef, HostListener, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { EstadoService, TemaService } from '../core/estado.service';
import { InactividadService } from '../core/inactividad.service';
import { fmt, fmtFecha } from '../core/formato';
import { SesionService } from '../core/sesion.service';

const NIVEL: Record<string, string> = { Healthy: 'healthy', Degraded: 'degraded', Unhealthy: 'unhealthy' };
const NIVEL_TXT: Record<string, string> = { Healthy: 'Operando', Degraded: 'Degradado', Unhealthy: 'Caído' };
const SERVICIOS: Record<string, string> = { database: 'Base de datos', inbox: 'Bandeja de avisos' };
const DATOS: Record<string, string> = { pendientes: 'Pendientes', rechazados: 'Rechazados', disco_libre_mb: 'Disco libre', pendiente_mas_viejo_utc: 'Pendiente más antiguo' };
const ROLES: Record<string, string> = { ROOT: 'Root', ADMIN: 'Administrador', OPERADOR: 'Operador', CONSULTA: 'Consulta' };

// Encabezado azul UNO con menú, estado del sistema, tema y usuario. Las páginas van dentro.
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  templateUrl: './shell.html',
  styleUrl: './shell.css',
})
export class Shell implements OnInit {
  protected readonly sesion = inject(SesionService);
  protected readonly estado = inject(EstadoService);
  protected readonly tema = inject(TemaService);
  protected readonly inactividad = inject(InactividadService);
  private readonly router = inject(Router);

  protected readonly panelAbierto = signal(false);
  protected readonly menuUsuario = signal(false);
  protected readonly anio = new Date().getFullYear();
  protected readonly rolTexto = computed(() => ROLES[this.sesion.rol() ?? ''] ?? '');

  protected readonly nivel = computed(() => NIVEL[this.estado.salud()?.estado ?? ''] ?? 'unhealthy');
  protected readonly nivelTexto = computed(() => {
    const s = this.estado.salud();
    return s ? (NIVEL_TXT[s.estado] ?? s.estado) : '…';
  });
  protected readonly servicios = computed(() => Object.entries(this.estado.salud()?.revisiones ?? {}).map(([k, s]) => ({
    nombre: SERVICIOS[k] ?? k,
    nivel: NIVEL[s.estado] ?? 'unhealthy',
    estado: (NIVEL_TXT[s.estado] ?? s.estado).toUpperCase(),
    mensaje: s.mensaje || 'Sin incidencias',
    datos: Object.entries(s.datos ?? {}).map(([dk, dv]) => ({
      etiqueta: DATOS[dk] ?? dk,
      valor: dk === 'disco_libre_mb' ? (Number(dv) / 1024).toFixed(1) + ' GB'
        : dk.endsWith('_utc') ? fmtFecha(String(dv)) : typeof dv === 'number' ? fmt(dv) : String(dv ?? ''),
      malo: dk === 'rechazados' && Number(dv) > 0,
    })),
  })));

  constructor() {
    const destroy = inject(DestroyRef);
    const t = setInterval(() => void this.estado.cargar().catch(() => undefined), 60000);
    destroy.onDestroy(() => clearInterval(t));
    this.inactividad.iniciar(destroy);

    // Auditoría: cada página que abre
    this.registrarVista(this.router.url);
    this.router.events.pipe(filter(e => e instanceof NavigationEnd), takeUntilDestroyed())
      .subscribe(e => this.registrarVista((e as NavigationEnd).urlAfterRedirects));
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
    if (!v) try { sessionStorage.setItem('unoStatusSeen', '1'); } catch { /* nada */ }
  }

  protected async salir(): Promise<void> {
    this.menuUsuario.set(false);
    await this.sesion.logout();
    await this.router.navigate(['/login']);
  }

  @HostListener('document:keydown.escape')
  protected cerrarMenus(): void { this.menuUsuario.set(false); }

  @HostListener('document:click', ['$event'])
  protected clicFuera(e: MouseEvent): void {
    if (!(e.target as HTMLElement).closest('.usuario')) this.menuUsuario.set(false);
  }
}
