// Cliente HTTP con timeout, detección offline y manejo uniforme de respuestas
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});

    function normalizeBaseUrl(rawUrl) {
        return (rawUrl || "").trim().replace(/\/+$/, "");
    }

    function isValidHttpUrl(url) {
        try {
            const parsed = new URL(url);
            return parsed.protocol === "http:" || parsed.protocol === "https:";
        } catch {
            return false;
        }
    }

    // Ejecuta fetch con tiempo límite para evitar pantallas colgadas
    async function request(baseUrl, path, options = {}) {
        const cleanUrl = normalizeBaseUrl(baseUrl);
        if (!isValidHttpUrl(cleanUrl)) {
            return {
                ok: false,
                status: 0,
                elapsedMs: 0,
                correlationId: "",
                data: { errorCode: "INVALID_API_URL" }
            };
        }

        if (typeof navigator !== "undefined" && navigator.onLine === false) {
            return {
                ok: false,
                status: 0,
                elapsedMs: 0,
                correlationId: "",
                data: { errorCode: "OFFLINE" }
            };
        }

        const timeoutMs = options.timeoutMs || VeriDoc.config.LIMITS.requestTimeoutMs;
        const controller = new AbortController();
        const timerId = window.setTimeout(() => controller.abort(), timeoutMs);
        const startedAt = performance.now();

        try {
            const response = await fetch(`${cleanUrl}${path}`, {
                method: options.method || "GET",
                headers: options.headers || {},
                body: options.body,
                signal: controller.signal
            });

            const elapsedMs = Math.round(performance.now() - startedAt);
            const correlationId = response.headers.get("X-Correlation-Id") || "";

            let data = {};
            try {
                data = await response.json();
            } catch {
                data = { errorCode: response.ok ? "" : "INTERNAL_SERVER_ERROR" };
            }

            return {
                ok: response.ok,
                status: response.status,
                elapsedMs,
                correlationId: data.correlationId || correlationId,
                data
            };
        } catch (err) {
            const isTimeout = err && err.name === "AbortError";
            return {
                ok: false,
                status: 0,
                elapsedMs: Math.round(performance.now() - startedAt),
                correlationId: "",
                data: { errorCode: isTimeout ? "REQUEST_TIMEOUT" : "NETWORK_UNREACHABLE" }
            };
        } finally {
            window.clearTimeout(timerId);
        }
    }

    VeriDoc.apiClient = {
        normalizeBaseUrl,
        isValidHttpUrl,
        request
    };
})(window);
