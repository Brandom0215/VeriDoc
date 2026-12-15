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
            forensicSecurity: document.getElementById("forensicSecurity"),
            forensicAutoExtract: document.getElementById("forensicAutoExtract"),
            dgiVerifyRow: document.getElementById("dgiVerifyRow"),
            dgiBtn: document.getElementById("btnVerifyDgi"),
            errorsSection: document.getElementById("errorsSection"),
            errorsBody: document.getElementById("errorsTableBody"),
            errorCount: document.getElementById("errorCountText"),
            warningsSection: document.getElementById("warningsSection"),
            warningsBody: document.getElementById("warningsTableBody"),
            warningCount: document.getElementById("warningCountText"),
            correlationId: document.getElementById("correlationIdText"),
            shaRow: document.getElementById("forensicSha256Row"),
            shaText: document.getElementById("forensicSha256Text"),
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
    function applyFieldErrors(errors, autoFocusEmpty = false) {
        const seen = new Set();
        let firstEmptyInvalid = null;

        errors.forEach((item) => {
            if (!item.field || seen.has(item.field)) return;
            const inputEl = document.getElementById(`field_${item.field}`);
            if (!inputEl) return;

            seen.add(item.field);
            inputEl.classList.add("input-invalid");
            if (!firstEmptyInvalid && !inputEl.value.trim()) firstEmptyInvalid = inputEl;

            const errorEl = document.getElementById(`error_${item.field}`);
            if (errorEl && item.message) {
                errorEl.textContent = item.message;
                errorEl.classList.remove("hidden");
            }
        });

        if (autoFocusEmpty && firstEmptyInvalid) firstEmptyInvalid.focus();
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

    // Verifica que la URL pertenezca por HTTPS al portal oficial de la DGI antes de habilitar enlace externo
    function getSafeOfficialDgiUrl(rawUrl) {
        if (!rawUrl || typeof rawUrl !== "string") return "";
        try {
            const parsed = new URL(rawUrl.trim());
            if (parsed.protocol !== "https:") return "";
            if (parsed.hostname.toLowerCase() !== "dgi-fep.mef.gob.pa") return "";
            return parsed.toString();
        } catch {
            return "";
        }
    }

    function formatMalwareStatus(status) {
        if (!status) return "No aplica";
        const normalized = String(status).toLowerCase();
        if (normalized === "clean") return "Archivo seguro";
        if (normalized === "malicious") return "Bloqueado por seguridad";
        if (normalized === "skipped") return "Revisión omitida";
        return "Revisado";
    }

    function formatAutoExtractLabel(forensics) {
        if (!forensics || !forensics.autoExtracted) return "Ingreso manual";
        const src = String(forensics.extractionSource || "").toLowerCase();
        if (src.includes("localpdf")) return "Datos leídos del PDF";
        if (src.includes("qrmrz") && (src.includes("ocr") || src.includes("tesseract"))) {
            return "Datos leídos de la cédula (OCR + QR/MRZ)";
        }
        if (src.includes("qrmrz")) return "Datos leídos del reverso (QR/MRZ)";
        if (src.includes("ocr") || src.includes("tesseract")) return "Datos leídos del documento (OCR)";
        return "Lectura automática";
    }

    function renderForensics(riskLevel, riskScore, forensics, officialDgiUrl) {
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

        if (ui.forensicSecurity) {
            ui.forensicSecurity.textContent = formatMalwareStatus(forensics && forensics.malwareScanStatus);
        }

        if (ui.forensicAutoExtract) {
            ui.forensicAutoExtract.textContent = formatAutoExtractLabel(forensics);
        }

        if (ui.dgiBtn && ui.dgiVerifyRow) {
            if (officialDgiUrl) {
                ui.dgiBtn.href = officialDgiUrl;
                ui.dgiVerifyRow.classList.remove("hidden");
            } else {
                ui.dgiBtn.href = "#";
                ui.dgiVerifyRow.classList.add("hidden");
            }
        }

        ui.forensicsCard.classList.remove("hidden");
    }

    function updateTechnicalDetails(apiResult) {
        const ui = getDom();
        const refId = apiResult.correlationId || "";
        ui.correlationId.textContent = refId || "Sin referencia";
        ui.copyRefBtn.classList.toggle("hidden", !refId);

        const sha256 = apiResult.data && apiResult.data.forensics && apiResult.data.forensics.fileSha256;
        if (ui.shaText && ui.shaRow) {
            if (sha256) {
                ui.shaText.textContent = sha256;
                ui.shaRow.classList.remove("hidden");
            } else {
                ui.shaText.textContent = "—";
                ui.shaRow.classList.add("hidden");
            }
        }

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

            const extractedQr = data.extractedDocument && data.extractedDocument.qrUrl;
            const officialDgiUrl = getSafeOfficialDgiUrl(extractedQr || hooks.declaredQrUrl);

            if (data.forensics || typeof data.riskScore === "number" || officialDgiUrl) {
                renderForensics(data.riskLevel, data.riskScore, data.forensics, officialDgiUrl);
            }

            if (errors.length > 0) {
                ui.errorCount.textContent = String(errors.length);
                ui.errorsSection.classList.remove("hidden");
                renderFindings(errors, ui.errorsBody);
                applyFieldErrors(errors, Boolean(data.forensics && data.forensics.autoExtracted));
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
