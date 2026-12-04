class CaptureToolGreeting extends HTMLElement {
  connectedCallback() {
    if (this.querySelector("button")) return;

    const button = document.createElement("button");
    button.type = "button";
    button.textContent = "Say hello";

    const message = document.createElement("p");
    message.setAttribute("role", "status");

    button.addEventListener("click", () => {
      message.textContent = "Hello from Capture Tool!";
    });

    this.append(button, message);
  }
}

customElements.define("capture-tool-greeting", CaptureToolGreeting);
