// Apply the personal site's saved theme before the stylesheet's first paint.
(() => {
  try {
    const preference = localStorage.getItem("shane-theme");
    document.documentElement.dataset.theme =
      preference === "light" || preference === "dark" ? preference : "auto";
  } catch {
    // CSS still follows the system theme if storage is unavailable.
  }
})();
