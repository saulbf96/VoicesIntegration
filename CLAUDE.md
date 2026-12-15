# Voices · UNO Contact Solutions Bureau

API .NET 10 (`VoicesIntegration.Api`, minimal APIs + Dapper + SPs en `dbo`) y front Angular 22 + Angular Material
(`VoicesIntegration.Web`, se compila a `VoicesIntegration.Api/wwwroot`).

## Regla principal

**No cambiar la lógica de negocio que ya funciona**: recuperación (subida, revisión, inserción, detener/cancelar),
webhook y bandeja, bloqueo de usuarios, auditoría. Los cambios de interfaz son solo de interfaz.

## Identidad visual ("panel corporativo")

- **Colores solo en `VoicesIntegration.Web/src/styles.scss`** como variables CSS (`--c-*`). En componentes no se escribe ningún hex.
  - Primario `--c-primario` #003087 (hover #012169), acento #009CDE, fondo de página #F6F8FB, tarjetas blancas, bordes #E6EAF0.
  - Texto: `--c-texto` #0F172A, `--c-texto-2` #475569, `--c-texto-3` #64748B.
    `--c-texto-3` **no** llega a 4.5:1 sobre el fondo de página: ahí usar `--c-texto-2` (sobre blanco sí sirve).
  - Pastillas de estado: `.pildora.ok` (verde), `.aviso` (ámbar), `.error` (rojo), `.proceso` (azul), sin clase = neutra.
  - Puntos: `.punto.ok / .error / .aviso` y gris sin clase (acciones de rutina).
- **Fuente única Inter** (`@fontsource-variable/inter`, servida por la app; nada de CDN).
- **Íconos Lucide** (`@lucide/angular`, `<svg lucideNombre>`), 18 px y trazo 1.5 (configurado en `app.config.ts`). Sin emojis.
- Botones en **tipo oración** ("Cargar reporte", no "CARGAR REPORTE"), radio de **8 px**, sin sombras pesadas ni degradados.
- Sin modo oscuro.
- Layout: barra lateral blanca de 220 px; debajo de 1024 px se vuelve menú desplegable. Login a pantalla dividida (panel azul a la izquierda).
- Componentes: Angular Material (diálogos, menús, selects, fechas, pestañas, stepper). Paneles laterales = `MatDialog` con `panelClass: 'cajon'`.
  Confirmaciones con `confirmar()` de `compartido/confirmar.ts`. Filtros compactos con la clase `.denso`.

## Texto, fechas y números (es-MX)

- Fechas: `fmtFecha` → "11 dic 2026 · 12:29 p. m."; `fmtDia` → "11 dic 2026". Nunca ISO a la vista.
- Números con separador de miles (`fmt`) y concordancia correcta (`plural(n, 'llamada', 'llamadas')`).
- Mensajes cortos, en español claro, sin tecnicismos. El error de login siempre es genérico: "Usuario o contraseña incorrectos."
- El año del pie es dinámico.

## Seguridad

- Consultas **siempre parametrizadas** (Dapper `DynamicParameters` / SPs). Nunca SQL concatenado.
- IP real con `ForwardedHeaders` confiando **solo** en proxies conocidos (`Security:ProxiesConocidos` + loopback).
- Usuarios nominales: cada persona con su usuario. `root` solo para emergencias; su uso queda marcado en la auditoría
  (pastilla "Root", filtro "Solo uso de root" y columna "Uso de root" en el CSV).
- Los permisos que el front muestra/oculta los vuelve a validar la API.
- Exportar CSV: sin fórmulas de Excel (prefijo `'`), UTF-8 con BOM, `;` como separador; la exportación queda auditada.

## Scripts SQL

Viven fuera del repo: `C:\Users\sbasilio\Desktop\Trabajos\VOICES\SCRIPTS-VOICES_API` (UTF-8 con BOM, `VERIFICAR.sql` revisa versiones).
Cambios de SP: correr el script en `voices_api` **antes** de desplegar la API.

## Pruebas (obligatorias antes de entregar)

- `dotnet test VoicesIntegration.Tests` — todo en verde.
- Front: `npx ng build` sin advertencias nuevas; `npx ng test --watch=false` (Vitest).
- Pantallas: `npx playwright test` (Chrome instalado; 1440 y 390 px) con la API arriba en `http://localhost:8093` y
  `VOICES_USUARIO` / `VOICES_CLAVE` en variables de entorno. Revisa desbordes, errores de consola, contraste 4.5:1 y foco con teclado.
  Capturas en `docs/capturas/`.
- Para levantar la API solo para probar: compilar a una carpeta temporal (no bloquear `bin\Debug`) y arrancarla con
  `Correo__Habilitado=false` para que el vigilante de alertas no mande correos.

## Forma de trabajo

- Pantalla por pantalla; compilar y probar al terminar cada una y decir qué cambió.
- No hacer commit: los hace el usuario. No tocar `VoicesIntegration.Domain/Blaster/CallResult.cs` sin preguntar.
