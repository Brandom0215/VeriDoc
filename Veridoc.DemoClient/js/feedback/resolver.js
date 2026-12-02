// Traduce errores de red, HTTP y códigos de la API a mensajes sencillos
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});

    function getFieldLabel(fieldName) {
        if (!fieldName) return "General";
        const labels = VeriDoc.config.FIELD_LABELS;
        return labels[fieldName] || fieldName;
    }

    function getDocumentLabel(documentType) {
        if (!documentType) return "Documento";
        return VeriDoc.config.DOCUMENT_LABELS[documentType] || documentType;
    }

    // Convierte un fallo HTTP o de red en una tarjeta de mensaje discreta
    function resolveErrorFeedback(statusCode, data) {
        const entries = VeriDoc.feedbackCatalog.ERROR_ENTRIES;
        const code = data && data.errorCode ? String(data.errorCode) : "";

        let base = entries[code];

        // Si el código no está mapeado, elige respaldo según el rango HTTP
        if (!base) {
            if (statusCode === 401) base = entries.INVALID_API_KEY;
            else if (statusCode === 413) base = entries.FILE_TOO_LARGE;
            else if (statusCode === 415) base = entries.UNSUPPORTED_FILE_SIGNATURE;
            else if (statusCode === 429) base = entries.RATE_LIMIT_EXCEEDED;
            else if (statusCode === 503) base = entries.DATABASE_UNAVAILABLE;
            else if (statusCode >= 500) base = entries.INTERNAL_SERVER_ERROR;
            else if (statusCode === 400) base = entries.INVALID_REQUEST_FORMAT;
            else {
                base = {
                    tone: "warn",
                    badge: "Aviso",
                    title: "No se pudo completar la solicitud",
                    message: "Revisa los datos ingresados e intenta nuevamente.",
                    hint: "Si el problema continúa, intenta más tarde.",
                    action: "retry"
                };
            }
        }

        // Usa mensaje/sugerencia del servidor cuando existan (ya vienen en tono amigable)
        return {
            tone: base.tone,
            badge: base.badge,
            title: base.title,
            message: (data && data.message) || base.message,
            hint: (data && data.actionHint) || base.hint || "",
            action: base.action || null
        };
    }

    // Construye el resumen del resultado cuando la validación sí se completó
    function resolveValidationVerdict(isValid, errorCount, warningCount) {
        if (isValid && warningCount === 0) {
            return {
                tone: "valid",
                badge: "Aprobado",
                title: "Documento válido",
                message: "Todos los datos cumplen con las verificaciones.",
                hint: ""
            };
        }

        if (isValid && warningCount > 0) {
            const plural = warningCount === 1 ? "observación" : "observaciones";
            return {
                tone: "warn",
                badge: "Revisar",
                title: "Válido con observaciones",
                message: `Los datos son correctos, pero hay ${warningCount} ${plural} por revisar.`,
                hint: "Revisa los avisos antes de dar por bueno el documento."
            };
        }

        const plural = errorCount === 1 ? "dato por corregir" : "datos por corregir";
        return {
            tone: "invalid",
            badge: "No válido",
            title: "Revisa el documento",
            message: `Encontramos ${errorCount} ${plural}.`,
            hint: "Corrige los campos señalados y vuelve a validar."
        };
    }

    VeriDoc.feedbackResolver = {
        getFieldLabel,
        getDocumentLabel,
        resolveErrorFeedback,
        resolveValidationVerdict
    };
})(window);
