import { expect, test } from '@playwright/test';
import { entrar, focoVisible, revisar, simularRecuperacion, vigilarConsola } from './ayudas';

// Recorre las pantallas en 1440 px y 390 px: capturas en docs/capturas, sin desbordes, sin errores en consola,
// contraste mínimo y foco visible con teclado.

test('Login', async ({ page }, info) => {
  const errores = vigilarConsola(page);
  await page.goto('/login');
  await expect(page.getByRole('heading', { name: 'Iniciar sesión' })).toBeVisible();
  await expect(page.getByText(`© ${new Date().getFullYear()} UNO Contact Solutions Bureau`)).toBeVisible();
  await revisar(page, info, '01-login');

  // Teclado: usuario → contraseña → mostrar → Entrar, con foco visible
  await page.focus('#usuario');
  for (let i = 0; i < 2; i++) { await page.keyboard.press('Tab'); expect(await focoVisible(page)).toBe(true); }

  // Error genérico
  await page.fill('#usuario', 'usuario-que-no-existe');
  await page.fill('#contrasena', 'contrasena-mala-123');
  await page.click('button[type=submit]');
  await expect(page.getByRole('alert')).toHaveText('Usuario o contraseña incorrectos.');
  await revisar(page, info, '02-login-error');
  expect(errores).toEqual([]);
});

test('Recuperar: pestañas y asistente de 4 pasos', async ({ page }, info) => {
  const errores = vigilarConsola(page);
  await simularRecuperacion(page);
  await entrar(page);
  await page.goto('/recuperar');
  await expect(page.getByRole('heading', { name: 'Recuperación' })).toBeVisible();
  await revisar(page, info, '03-recuperar-cargas');

  await page.getByRole('tab', { name: /Días con faltantes/ }).click();
  await expect(page.getByRole('tab', { name: /Días con faltantes \(\d+\)/ })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Mes siguiente' })).toBeDisabled();
  await revisar(page, info, '04-recuperar-calendario');
  await page.getByRole('tab', { name: 'Cargas' }).click();

  // Asistente
  await page.getByRole('button', { name: 'Cargar reporte' }).click();
  const dlg = page.getByRole('dialog');
  const siguiente = () => dlg.getByRole('button', { name: 'Siguiente' }).filter({ visible: true });
  await expect(dlg.getByText('¿Qué reporte vas a subir?')).toBeVisible();
  await expect(siguiente()).toBeDisabled();
  await revisar(page, info, '05-asistente-1-tipo');

  await dlg.getByRole('radio', { name: /Llamadas/ }).click();
  await expect(dlg.getByText('Elige el día que falló', { exact: false })).toBeVisible();
  await expect(dlg.getByRole('radio', { name: /Lo guarda el webhook/ })).toBeDisabled();
  await revisar(page, info, '06-asistente-2-dia');

  await dlg.getByRole('radio', { name: /Faltan ~3,120/ }).click();
  await siguiente().click();
  await expect(dlg.getByText('Sube el reporte de llamadas', { exact: false })).toBeVisible();

  // Archivo no válido: no deja seguir
  await dlg.locator('input[type=file]').setInputFiles({ name: 'reporte.xlsx', mimeType: 'application/octet-stream', buffer: Buffer.from('x') });
  await expect(dlg.getByRole('alert')).toHaveText('Solo se aceptan archivos .csv o .zip.');
  await expect(siguiente()).toBeDisabled();
  await dlg.locator('input[type=file]').setInputFiles({ name: 'reporte-blaster-prueba.csv', mimeType: 'text/csv', buffer: Buffer.from('identifier\n1\n') });
  await revisar(page, info, '07-asistente-3-reporte');

  await siguiente().click();
  await expect(dlg.getByText('Faltantes estimados')).toBeVisible();
  await expect(dlg.getByText('~3,120 llamadas (estimado)')).toBeVisible();
  await revisar(page, info, '08-asistente-4-confirmar');

  // Subida y revisión simuladas
  await dlg.getByRole('button', { name: 'Subir y recuperar' }).click();
  await expect(dlg.getByText('Faltan 3,120 llamadas', { exact: true })).toBeVisible();
  await expect(dlg.getByRole('button', { name: 'Insertar 3,120 faltantes' })).toBeVisible();
  await revisar(page, info, '09-asistente-resultado');
  await dlg.getByRole('button', { name: 'Cerrar y seguir en segundo plano' }).click();
  expect(errores).toEqual([]);
});

test('Días con faltantes: calendario mensual, panel del día y "Elegir otra fecha"', async ({ page }, info) => {
  const errores = vigilarConsola(page);
  await simularRecuperacion(page);
  await entrar(page);
  await page.goto('/recuperar');
  await page.getByRole('tab', { name: /Días con faltantes/ }).click();

  const hoy = new Date();
  const MESES = ['Enero', 'Febrero', 'Marzo', 'Abril', 'Mayo', 'Junio', 'Julio', 'Agosto', 'Septiembre', 'Octubre', 'Noviembre', 'Diciembre'];
  await expect(page.getByRole('heading', { name: `${MESES[hoy.getMonth()]} ${hoy.getFullYear()}` })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Mes siguiente' })).toBeDisabled();
  await expect(page.locator('.dia.hoy')).toContainText('Webhook');

  // Mes anterior, SMS y de vuelta a Llamadas
  await page.getByRole('button', { name: 'Mes anterior' }).click();
  const ant = new Date(hoy.getFullYear(), hoy.getMonth() - 1, 12);
  await expect(page.getByRole('heading', { name: `${MESES[ant.getMonth()]} ${ant.getFullYear()}` })).toBeVisible();
  await page.getByRole('radio', { name: 'SMS' }).click();
  await expect(page.locator('.dia.faltan').first()).toBeVisible();
  await page.getByRole('radio', { name: 'Llamadas' }).click();
  await expect(page.locator('.mes-resumen')).toContainText('Días con faltantes');
  await revisar(page, info, '04a-calendario-mes-anterior');

  // Panel del día 12 (con faltantes)
  const dma = `12/${String(ant.getMonth() + 1).padStart(2, '0')}/${ant.getFullYear()}`;
  await page.getByRole('button', { name: new RegExp(dma.replace(/\//g, '\\/') + ': Faltan') }).click();
  const panel = page.getByRole('dialog');
  await expect(panel.getByText('En Voices')).toBeVisible();
  await expect(panel.getByText('Último cálculo')).toBeVisible();
  await revisar(page, info, '04b-calendario-panel-dia');
  await panel.getByRole('button', { name: 'Recalcular' }).click();
  await expect(panel.getByText('Listo: se recalculó', { exact: false })).toBeVisible();

  // Recuperar → asistente con ese día ya elegido en "Elegir otra fecha"
  await panel.getByRole('button', { name: 'Recuperar' }).click();
  const dlg = page.getByRole('dialog', { name: 'Cargar reporte de Voices' });
  await dlg.getByRole('button', { name: 'Siguiente' }).filter({ visible: true }).click();
  await expect(dlg.getByRole('textbox', { name: 'Día del reporte' })).toHaveValue(dma);
  await expect(dlg.getByText(`Elegiste ${dma}.`)).toBeVisible();
  await revisar(page, info, '04c-asistente-otra-fecha');

  // Rango de días: más de 7 no deja seguir; 7 sí
  await dlg.getByRole('radio', { name: 'Rango de días' }).click();
  const r = (d: number) => `${String(d).padStart(2, '0')}/${String(ant.getMonth() + 1).padStart(2, '0')}/${ant.getFullYear()}`;
  await dlg.getByRole('textbox', { name: 'Desde' }).fill(r(1));
  await dlg.getByRole('textbox', { name: 'Hasta' }).fill(r(10));
  await dlg.getByRole('textbox', { name: 'Hasta' }).press('Tab');
  await expect(dlg.getByRole('alert')).toContainText('Máximo 7 días seguidos');
  await expect(dlg.getByRole('button', { name: 'Siguiente' }).filter({ visible: true })).toBeDisabled();
  await dlg.getByRole('textbox', { name: 'Hasta' }).fill(r(7));
  await dlg.getByRole('textbox', { name: 'Hasta' }).press('Tab');
  await expect(dlg.getByText(`Elegiste ${r(1)} al ${r(7)}.`)).toBeVisible();
  await expect(dlg.getByRole('button', { name: 'Siguiente' }).filter({ visible: true })).toBeEnabled();

  // Calendario con los días con faltantes en amarillo
  await dlg.getByRole('button', { name: 'Abrir calendario' }).click();
  await expect(page.locator('.mat-calendar-body-cell.dia-faltan').first()).toBeVisible();
  await revisar(page, info, '04d-asistente-rango-calendario');
  await page.keyboard.press('Escape');
  expect(errores).toEqual([]);
});

test('Usuarios: tabla, menú ⋮ y cajón (sin guardar nada)', async ({ page }, info) => {
  const errores = vigilarConsola(page);
  await entrar(page);
  await page.goto('/usuarios');
  await expect(page.getByRole('heading', { name: 'Usuarios', level: 1 })).toBeVisible();
  await expect(page.locator('table.usuarios tbody tr').first()).toBeVisible();
  await revisar(page, info, '10-usuarios');

  // Menú ⋮ de la primera fila que lo tenga
  await page.getByRole('button', { name: /^Acciones para / }).first().click();
  await expect(page.getByRole('menuitem', { name: 'Editar' })).toBeVisible();
  await revisar(page, info, '11-usuarios-menu');
  await page.keyboard.press('Escape');

  // Cajón de nuevo usuario: el botón no se activa sin datos; se cierra sin guardar
  await page.getByRole('button', { name: 'Nuevo usuario' }).click();
  const cajon = page.getByRole('dialog');
  await expect(cajon.getByRole('heading', { name: 'Nuevo usuario' })).toBeVisible();
  await expect(cajon.getByRole('button', { name: 'Crear usuario' })).toBeDisabled();
  await expect(cajon.getByRole('textbox', { name: 'Usuario', exact: true })).toBeFocused();
  await revisar(page, info, '12-usuarios-cajon');
  await cajon.getByRole('button', { name: 'Cancelar' }).click();
  await expect(cajon).toBeHidden();
  expect(errores).toEqual([]);
});

test('Auditoría: filtros, detalle, solo root y CSV', async ({ page }, info) => {
  const errores = vigilarConsola(page);
  await entrar(page);
  await page.goto('/auditoria');
  await expect(page.getByRole('heading', { name: 'Auditoría', level: 1 })).toBeVisible();
  await expect(page.locator('table.aud tbody tr.clic').first()).toBeVisible();   // el login de la prueba ya quedó hoy
  await revisar(page, info, '13-auditoria');

  // Uso de root marcado
  await page.getByRole('button', { name: 'Solo uso de root' }).click();
  await expect(page.getByRole('button', { name: 'Solo uso de root' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('table.aud tbody tr.clic').first().locator('.pildora', { hasText: 'Root' })).toBeVisible();

  // Panel lateral con el detalle
  await page.locator('table.aud tbody tr.clic').first().click();
  const panel = page.getByRole('dialog');
  await expect(panel.getByText('Uso de root')).toBeVisible();
  await revisar(page, info, '14-auditoria-detalle');
  await panel.getByRole('button', { name: 'Cerrar' }).click();
  await expect(panel).toBeHidden();

  // Exportar CSV con los mismos filtros
  const [descarga] = await Promise.all([page.waitForEvent('download'), page.getByRole('button', { name: 'Exportar CSV' }).click()]);
  expect(descarga.suggestedFilename()).toMatch(/^auditoria-\d{8}-\d{4}\.csv$/);
  const texto = (await import('node:fs')).readFileSync(await descarga.path(), 'utf8');
  expect(texto.charCodeAt(0)).toBe(0xFEFF);   // BOM para Excel
  const lineas = texto.slice(1).trim().split('\r\n');
  expect(lineas[0]).toBe('Id;Fecha;Usuario;Uso de root;Acción;Resultado;Sobre qué;Detalle;IP;Equipo;Navegador');
  expect(lineas.length).toBeGreaterThan(1);
  expect(lineas.slice(1).every(l => l.split(';')[2] === 'root' && l.split(';')[3] === 'Sí')).toBe(true);
  expect(errores).toEqual([]);
});

test('Cambiar mi contraseña', async ({ page }, info) => {
  const errores = vigilarConsola(page);
  await entrar(page);
  await page.goto('/cambiar-contrasena');
  await expect(page.getByRole('heading', { name: 'Cambiar mi contraseña', level: 1 })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Guardar contraseña' })).toBeDisabled();
  await revisar(page, info, '15-cambiar-contrasena');
  expect(errores).toEqual([]);
});
