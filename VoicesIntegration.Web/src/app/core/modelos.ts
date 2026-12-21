// Lo que manda la API (mismos nombres que los records de .NET en camelCase)

export type Rol = 'ROOT' | 'ADMIN' | 'OPERADOR' | 'CONSULTA';
export type PaginaPermiso = 'RECUPERAR' | 'USUARIOS' | 'AUDITORIA';

export interface UsuarioSesion {
  id: number;
  usuario: string;
  nombre: string;
  rol: Rol;
  paginas: PaginaPermiso[];
  debeCambiar: boolean;
}

export interface Sesion {
  autenticado: boolean;
  usuario: UsuarioSesion | null;
  csrf: string;
  minutosInactividad: number;
  mantenimiento: EstadoMantenimiento;
}

export interface EstadoMantenimiento {
  activo: boolean;
  mensaje: string | null;
  fecha: string | null;   // solo root
  por: string | null;     // solo root
}

export interface Usuario {
  id: number;
  usuario: string;
  nombre: string;
  correo: string | null;
  rol: Rol;
  paginas: PaginaPermiso[];
  activo: boolean;
  bloqueado: boolean;
  bloqueadoHasta: string | null;
  intentosFallidos: number;
  debeCambiar: boolean;
  ultimoAcceso: string | null;
  ultimoCambioContrasena: string | null;
  fechaAlta: string;
  creadoPor: string | null;
  fechaActualizacion: string;
  actualizadoPor: string | null;
}

export interface RegistroAuditoria {
  idAuditoria: number;
  fecha: string;
  usuario: string | null;
  accion: string;
  resultado: 'OK' | 'FALLO' | 'NEGADO';
  objetivo: string | null;
  detalle: string | null;
  ip: string | null;
  equipo: string | null;
  navegador: string | null;
}

export interface Pagina<T> {
  total: number;
  items: T[];
}

export type Canal = 'BLASTER' | 'SMS';

export interface Recuperacion {
  jobId: string;
  archivo: string;
  tamanoBytes: number;
  usuario: string | null;
  estado: string;
  filasLeidas: number;
  filasSinMarcar: number | null;
  yaExistian: number | null;
  faltantes: number | null;
  insertadas: number | null;
  aNumActualizados: number | null;
  desde: string | null;
  hasta: string | null;
  mensaje: string | null;
  fechaSubida: string;
  fechaActualizacion: string;
  canal: Canal;
  omitidas: number | null;
  corte: string | null;
}

export interface Salud {
  estado: 'Healthy' | 'Degraded' | 'Unhealthy' | string;
  revisiones: Record<string, { estado: string; mensaje: string | null; datos: Record<string, unknown> }>;
}

export interface Huecos {
  fecha: string;
  horas: unknown[];
  ventanasSinServicio: { desde: string; hasta: string; avisos_Blaster_Cerca?: number; avisos_Sms_Cerca?: number }[];
  horarioInicio: string;
  horarioFin: string;
}

export interface Mantenimiento {
  activo: boolean;
  mensaje: string | null;
}

// GET /api/reportes/faltantes?dias=N
export type EstadoDia = 'COMPLETO' | 'FALTA_SUBIR' | 'FALTA_INSERTAR' | 'RECUPERANDO' | 'ESPERANDO_BANDEJA' | 'SIN_DATOS' | 'HOY';

export interface CanalDia {
  canal: Canal;
  estado: EstadoDia;
  guardados: number;
  faltan: number;
  faltanEsEstimado: boolean;
  enVoices: number;
  minutosSinServicio: number;
  cortes: { desde: string; hasta: string; minutos: number; estado: EstadoDia }[];
}

export interface DiaFaltantes {
  fecha: string;          // AAAA-MM-DD (hora de México)
  hoy: boolean;
  conFaltantes: boolean;
  totalFaltan: number;
  canales: CanalDia[];
}

export interface Faltantes {
  generado: string;
  bandejaPendientes: number;
  dias: DiaFaltantes[];
}

/* ---------- Resumen diario (pestaña "Días con faltantes", tabla ResumenDiarioVoices) ---------- */
export type TipoResumen = 'Llamadas' | 'SMS';
export interface ResumenDia {
  fecha: string;                 // AAAA-MM-DD
  tipo: TipoResumen;
  enVoices: number;
  guardados: number;
  faltantes: number;
  faltantesEsEstimado: boolean;  // aún no se revisa un reporte de ese día: el número es un estimado
  fechaCalculo: string;
  calculadoPor: string;
}
export interface ResumenMes {
  anio: number; mes: number; tipo: TipoResumen;
  hoy: string;                   // AAAA-MM-DD (hora de México, según la API)
  historiaDesde: string;         // antes de esta fecha no se puede recalcular
  diasConFaltantes: number;
  totalFaltantes: number;
  dias: ResumenDia[];
}
