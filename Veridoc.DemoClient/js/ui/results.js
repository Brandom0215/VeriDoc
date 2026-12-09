// Renderizado limpio del diagnóstico, alertas por campo y detalles técnicos opcionales
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});
    let domCache = null;

    // Cachea los nodos fijos del panel derecho para evitar búsquedas repetidas en el DOM
    function getDom() {
        if (domCache) return domCache;
        domCache = {
            emptyState: document.getElementById("emptyResultState"),
            activeState: document.getElementById("activeResultState"),
            summaryCard: document.getElementById("resultSummaryCard"),
            verdictBadge: document.getElementById("verdictBadge"),
            resultTitle: document.getElementById("resultTitle"),
            resultDescription: document.getElementById("resultDescription"),
            resultHint: document.getElementById("resultHint"),
            resultActions: document.getElementById("resultActions"),
            forensicsCard: document.getElementById("forensicsCard"),
            riskBadge: document.getElementById("riskBadge"),
            riskBarFill: document.getElementById("riskBarFill"),
            forensicSoftware: document.getElementById("forensicSoftware"),
            forensicCrossCheck: document.getElementById("forensicCrossCheck"),
            errorsSection: document.getElementById("errorsSection"),
            errorsBody: document.getElementById("errorsTableBody"),
            errorCount: document.getElementById("errorCountText"),
            warningsSection: document.getElementById("warningsSection"),
            warningsBody: document.getElementById("warningsTableBody"),
            warningCount: document.getElementById("warningCountText"),
            correlationId: document.getElementById("correlationIdText"),
            jsonViewer: document.getElementById("responseJsonViewer"),
            copyRefBtn: document.getElementById("btnCopyReference")
        };
        return domCache;
    }

    function clearFieldErrors(container) {
        if (!container) return;
        container.querySelectorAll("input").forEach((inp) => inp.classList.remove("input-invalid"));
        container.querySelectorAll(".field-error").forEach((el) => {
            el.textContent = "";
            el.classList.add("hidden");
        });
    }

    // Muestra el primer mensaje de error debajo de cada campo afectado
    function applyFieldErrors(errors) {
        const seen = new Set();

        errors.forEach((item) => {
            if (!item.field || seen.has(item.field)) return;
            const inputEl = document.getElementById(`field_${item.field}`);
            if (!inputEl) return;

            seen.add(item.field);
            inputEl.classList.add("input-invalid");

            const errorEl = document.getElementById(`error_${item.field}`);
            if (errorEl && item.message) {
                errorEl.textContent = item.message;
                errorEl.classList.remove("hidden");
            }
        });
    }

    function resetPanel() {
        const ui = getDom();
        ui.emptyState.classList.remove("hidden");
        ui.activeState.classList.add("hidden");
    }

    function setVerdictCard(feedback, hooks) {
        const ui = getDom();

        ui.summaryCard.className = `verdict-card state-${feedback.tone}`;
        ui.verdictBadge.textContent = feedback.badge;
        ui.resultTitle.textContent = feedback.title;
        ui.resultDescription.textContent = feedback.message;

        if (feedback.hint) {
            ui.resultHint.textContent = feedback.hint;
            ui.resultHint.classList.remove("hidden");
        } else {
            ui.resultHint.textContent = "";
            ui.resultHint.classList.add("hidden");
        }

        ui.resultActions.replaceChildren();
        if (feedback.action === "retry" && hooks.onRetry) {
            ui.resultActions.appendChild(createActionButton("Reintentar", hooks.onRetry));
            ui.resultActions.classList.remove("hidden");
        } else if (feedback.action === "settings" && hooks.onOpenSettings) {
            ui.resultActions.appendChild(createActionButton("Abrir configuración", hooks.onOpenSettings));
            ui.resultActions.classList.remove("hidden");
        } else {
            ui.resultActions.classList.add("hidden");
        }
    }

    function createActionButton(label, handler) {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "verdict-action-btn";
        btn.textContent = label;
        btn.addEventListener("click", handler);
        return btn;
    }

    function renderFindings(items, tbody) {
        const fragment = document.createDocumentFragment();

        items.forEach((item) => {
            const tr = document.createElement("tr");

            const tdField = document.createElement("td");
            tdField.className = "finding-field";
            tdField.textContent = VeriDoc.feedbackResolver.getFieldLabel(item.field);

            const tdMsg = document.createElement("td");
            tdMsg.textContent = item.message || "Revisa este dato.";

            tr.append(tdField, tdMsg);
            fragment.appendChild(tr);
        });

        tbody.replaceChildren(fragment);
    }

    function renderForensics(riskLevel, riskScore, forensics) {
        const ui = getDom();
        const score = typeof riskScore === "number" ? Math.max(0, Math.min(100, riskScore)) : 0;
        const level = (riskLevel || "Low").toLowerCase();
        const labels = { low: "Riesgo bajo", medium: "Riesgo medio", high: "Riesgo alto" };

        ui.riskBadge.textContent = labels[level] || "Riesgo bajo";
        ui.riskBadge.className = `risk-badge risk-${level}`;

        ui.riskBarFill.style.width = `${score}%`;
        ui.riskBarFill.className = `risk-bar-fill ${level === "medium" ? "fill-medium" : level === "high" ? "fill-high" : ""}`;

        ui.forensicSoftware.textContent = (forensics && forensics.detectedSoftware) || "Sin edición detectada";

        if (forensics && typeof forensics.crossCheckMatched === "boolean") {
            ui.forensicCrossCheck.textContent = forensics.crossCheckMatched ? "Los datos coinciden" : "Se encontraron diferencias";
        } else if (forensics && (forensics.qrDecoded || forensics.mrzDecoded)) {
            ui.forensicCrossCheck.textContent = "Código leído correctamente";
        } else {
            ui.forensicCrossCheck.textContent = "No aplica";
        }

        ui.forensicsCard.classList.remove("hidden");
    }

    function updateTechnicalDetails(apiResult) {
        const ui = getDom();
        const refId = apiResult.correlationId || "";
        ui.correlationId.textContent = refId || "Sin referencia";
        ui.copyRefBtn.classList.toggle("hidden", !refId);
        ui.jsonViewer.textContent = JSON.stringify(apiResult.data || {}, null, 2);
    }

    function renderOutcome(apiResult, hooks = {}) {
        const ui = getDom();
        ui.emptyState.classList.add("hidden");
        ui.activeState.classList.remove("hidden");

        ui.forensicsCard.classList.add("hidden");
        ui.errorsSection.classList.add("hidden");
        ui.warningsSection.classList.add("hidden");
        ui.errorsBody.replaceChildren();
        ui.warningsBody.replaceChildren();

        updateTechnicalDetails(apiResult);

        const data = apiResult.data || {};
        if (apiResult.ok && typeof data.isValid === "boolean") {
            const errors = Array.isArray(data.errors) ? data.errors : [];
            const warnings = Array.isArray(data.warnings) ? data.warnings : [];

            const verdict = VeriDoc.feedbackResolver.resolveValidationVerdict(
                data.isValid,
                errors.length,
                warnings.length
            );
            setVerdictCard(verdict, hooks);

            if (data.extractedDocument && typeof data.extractedDocument === "object" && hooks.onExtractedDocument) {
                const updated = hooks.onExtractedDocument(data.extractedDocument);
                if (updated) {
                    VeriDoc.toast.show(VeriDoc.feedbackCatalog.QUICK_MESSAGES.autoExtracted, "info");
                }
            }

            if (data.forensics || typeof data.riskScore === "number") {
                renderForensics(data.riskLevel, data.riskScore, data.forensics);
            }

            if (errors.length > 0) {
                ui.errorCount.textContent = String(errors.length);
                ui.errorsSection.classList.remove("hidden");
                renderFindings(errors, ui.errorsBody);
                applyFieldErrors(errors);
            }

            if (warnings.length > 0) {
                ui.warningCount.textContent = String(warnings.length);
                ui.warningsSection.classList.remove("hidden");
                renderFindings(warnings, ui.warningsBody);
            }
            return;
        }

        // Errores de conexión, acceso, archivo rechazado o servidor
        const errorFeedback = VeriDoc.feedbackResolver.resolveErrorFeedback(apiResult.status, data);
        setVerdictCard(errorFeedback, hooks);
    }

    VeriDoc.resultsUi = {
        clearFieldErrors,
        resetPanel,
        renderOutcome
    };
})(window);
