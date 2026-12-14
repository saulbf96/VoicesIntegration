// Aplica el modo claro/oscuro guardado antes de que se pinte la pagina (evita el parpadeo)
(function () {
  var t = 'light';
  try {
    t = localStorage.getItem('unoTheme') || (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');
  } catch (e) { }
  document.documentElement.dataset.theme = t === 'dark' ? 'dark' : 'light';
})();
