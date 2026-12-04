const themeStorageKey = "shane-theme";
const normalizeTheme = (value) => value === "light" || value === "dark" ? value : "auto";

class ThemeSwitcher extends HTMLElement {
  connectedCallback() {
    this.controller?.abort();
    this.controller = new AbortController();
    const { signal } = this.controller;
    const inputs = [...this.querySelectorAll('input[name="theme"]')];

    const render = (value) => {
      const preference = normalizeTheme(value);
      document.documentElement.dataset.theme = preference;
      inputs.forEach((input) => { input.checked = input.value === preference; });
    };

    this.addEventListener("change", (event) => {
      if (!inputs.includes(event.target) || !event.target.checked) return;
      const preference = normalizeTheme(event.target.value);
      render(preference);
      try {
        if (preference === "auto") localStorage.removeItem(themeStorageKey);
        else localStorage.setItem(themeStorageKey, preference);
      } catch {
        // Theme selection still works for this visit when storage is blocked.
      }
    }, { signal });

    window.addEventListener("storage", (event) => {
      if (event.key === themeStorageKey || event.key === null) render(event.newValue);
    }, { signal });

    render(document.documentElement.dataset.theme);
    this.hidden = false;
  }

  disconnectedCallback() {
    this.controller?.abort();
  }
}

class ScreenshotViewer extends HTMLElement {
  connectedCallback() {
    if (this.dialog) return;

    const dialog = document.createElement("dialog");
    if (typeof dialog.showModal !== "function") return;
    dialog.className = "screenshot-dialog";
    dialog.setAttribute("aria-label", "Screenshot preview");
    dialog.innerHTML = `
      <form method="dialog"><button class="button" autofocus>Close preview</button></form>
      <figure><img alt=""><figcaption></figcaption></figure>
    `;
    this.append(dialog);
    this.dialog = dialog;

    const image = dialog.querySelector("img");
    const caption = dialog.querySelector("figcaption");
    let opener;

    this.querySelectorAll("a[data-screenshot]").forEach((link) => {
      link.setAttribute("aria-haspopup", "dialog");
    });

    this.addEventListener("click", (event) => {
      const link = event.target.closest("a[data-screenshot]");
      if (!link || !this.contains(link) || event.button !== 0 ||
          event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      event.preventDefault();
      opener = link;
      image.src = link.href;
      image.alt = link.querySelector("img").alt;
      caption.textContent = link.dataset.caption;
      dialog.showModal();
      document.documentElement.classList.add("screenshot-open");
    });

    dialog.addEventListener("click", (event) => {
      if (event.target !== dialog) return;
      const bounds = dialog.getBoundingClientRect();
      if (event.clientX < bounds.left || event.clientX > bounds.right ||
          event.clientY < bounds.top || event.clientY > bounds.bottom) dialog.close();
    });

    dialog.addEventListener("close", () => {
      document.documentElement.classList.remove("screenshot-open");
      opener?.focus({ preventScroll: true });
    });
  }

  disconnectedCallback() {
    this.dialog?.close();
    document.documentElement.classList.remove("screenshot-open");
  }
}

customElements.define("theme-switcher", ThemeSwitcher);
customElements.define("screenshot-viewer", ScreenshotViewer);
