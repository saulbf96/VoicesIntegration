// Mismas reglas que ReglasUsuario.ValidarContrasena en la API (la API es la que manda)
export interface Regla { texto: string; ok: boolean }

export function reglasContrasena(nueva: string, usuario: string): Regla[] {
  return [
    { texto: 'Al menos 10 caracteres', ok: nueva.length >= 10 && nueva.length <= 128 },
    { texto: 'Al menos una letra y un número', ok: /\p{L}/u.test(nueva) && /\d/.test(nueva) },
    { texto: 'Sin espacios al inicio o al final', ok: nueva.length > 0 && nueva.trim() === nueva },
    { texto: 'Que no contenga tu usuario', ok: !!nueva && (!usuario || !nueva.toLowerCase().includes(usuario.toLowerCase())) },
  ];
}
