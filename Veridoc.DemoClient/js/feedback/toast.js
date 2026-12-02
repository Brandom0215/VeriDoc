// Notificaciones discretas en la esquina inferior (accesibles con aria-live)
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});
    const MAX_TOASTS = 3;
    const DEFAULT_DURATION_MS = 3400;

    function show(message, tone = "info", durationMs = DEFAULT_DURATION_MS) {
        const container = document.getElementById("toastContainer");
        if (!container || !message) return;

        // Evita acumular demasiados avisos en pantalla
        while (container.children.length >= MAX_TOASTS) {
            container.removeChild(container.firstElementChild);
        }

        const toast = document.createElement("div");
        toast.className = `toast toast-${tone}`;
        toast.setAttribute("role", tone === "error" ? "alert" : "status");

        const dot = document.createElement("span");
        dot.className = "toast-dot";
        dot.setAttribute("aria-hidden", "true");

        const text = document.createElement("span");
        text.className = "toast-text";
        text.textContent = message;

        toast.append(dot, text);
        container.appendChild(toast);

        const removeToast = () => {
            if (!toast.parentNode) return;
            toast.classList.add("toast-leaving");
            window.setTimeout(() => toast.remove(), 180);
        };

        toast.addEventListener("click", removeToast);
        window.setTimeout(removeToast, durationMs);
    }

    VeriDoc.toast = { show };
})(window);
