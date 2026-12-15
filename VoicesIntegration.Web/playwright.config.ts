import { defineConfig } from '@playwright/test';

// Pruebas de pantalla contra la API corriendo (dotnet run, perfil http → http://localhost:8093).
// Usuario y contraseña por variables de entorno (no se guardan en el repo):
//   $env:VOICES_USUARIO='root'; $env:VOICES_CLAVE='...'; npx playwright test
// Capturas en ../docs/capturas/
export default defineConfig({
  testDir: './e2e',
  timeout: 60_000,
  fullyParallel: false,
  workers: 1,
  reporter: [['list']],
  use: {
    baseURL: process.env['VOICES_URL'] ?? 'http://localhost:8093',
    channel: 'chrome',          // usa el Chrome instalado (no descarga navegadores)
    locale: 'es-MX',
    timezoneId: 'America/Mexico_City',
  },
  projects: [
    { name: 'escritorio', use: { viewport: { width: 1440, height: 900 } } },
    { name: 'celular', use: { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } },
  ],
});
