// Renderizado limpio del diagnóstico, alertas por campo y detalles técnicos opcionales
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});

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
        document.getElementById("emptyResultState").classList.remove("hidden");
        document.getElementById("activeResultState").classList.add("hidden");
    }

    function setVerdictCard(feedback, hooks) {
        const card = document.getElementById("resultSummaryCard");
        const badge = document.getElementById("verdictBadge");
        const title = document.getElementById("resultTitle");
        const desc = document.getElementById("resultDescription");
        const hintEl = document.getElementById("resultHint");
        const actionsEl = document.getElementById("resultActions");

        card.className = `verdict-card state-${feedback.tone}`;
        badge.textContent = feedback.badge;
        title.textContent = feedback.title;
        desc.textContent = feedback.message;

        if (feedback.hint) {
            hintEl.textContent = feedback.hint;
            hintEl.classList.remove("hidden");
        } else {
            hintEl.textContent = "";
            hintEl.classList.add("hidden");
        }

        actionsEl.innerHTML = "";
        if (feedback.action === "retry" && hooks.onRetry) {
            const btn = createActionButton("Reintentar", hooks.onRetry);
            actionsEl.appendChild(btn);
            actionsEl.classList.remove("hidden");
        } else if (feedback.action === "settings" && hooks.onOpenSettings) {
            const btn = createActionButton("Abrir configuración", hooks.onOpenSettings);
            actionsEl.appendChild(btn);
            actionsEl.classList.remove("hidden");
        } else {
            actionsEl.classList.add("hidden");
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

        tbody.innerHTML = "";
        tbody.appendChild(fragment);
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

    function renderForensics(riskLevel, riskScore, forensics, officialDgiUrl) {
        const card = document.getElementById("forensicsCard");
        const badge = document.getElementById("riskBadge");
        const bar = document.getElementById("riskBarFill");
        const softwareEl = document.getElementById("forensicSoftware");
        const crossEl = document.getElementById("forensicCrossCheck");
        const securityEl = document.getElementById("forensicSecurity");
        const autoExtractEl = document.getElementById("forensicAutoExtract");
        const dgiRow = document.getElementById("dgiVerifyRow");
        const dgiBtn = document.getElementById("btnVerifyDgi");

        const score = typeof riskScore === "number" ? Math.max(0, Math.min(100, riskScore)) : 0;
        const level = (riskLevel || "Low").toLowerCase();
        const labels = { low: "Riesgo bajo", medium: "Riesgo medio", high: "Riesgo alto" };

        badge.textContent = labels[level] || "Riesgo bajo";
        badge.className = `risk-badge risk-${level}`;

        bar.style.width = `${score}%`;
        bar.className = `risk-bar-fill ${level === "medium" ? "fill-medium" : level === "high" ? "fill-high" : ""}`;

        softwareEl.textContent = (forensics && forensics.detectedSoftware) || "Sin edición detectada";

        if (forensics && typeof forensics.crossCheckMatched === "boolean") {
            crossEl.textContent = forensics.crossCheckMatched ? "Los datos coinciden" : "Se encontraron diferencias";
        } else if (forensics && (forensics.qrDecoded || forensics.mrzDecoded)) {
            crossEl.textContent = "Código leído correctamente";
        } else {
            crossEl.textContent = "No aplica";
        }

        securityEl.textContent = formatMalwareStatus(forensics && forensics.malwareScanStatus);
        autoExtractEl.textContent = forensics && forensics.autoExtracted
            ? "Datos leídos del PDF"
            : "Ingreso manual";

        if (officialDgiUrl) {
            dgiBtn.href = officialDgiUrl;
            dgiRow.classList.remove("hidden");
        } else {
            dgiBtn.href = "#";
            dgiRow.classList.add("hidden");
        }

        card.classList.remove("hidden");
    }

    function updateTechnicalDetails(apiResult) {
        const refEl = document.getElementById("correlationIdText");
        const jsonEl = document.getElementById("responseJsonViewer");
        const copyBtn = document.getElementById("btnCopyReference");
        const shaRow = document.getElementById("forensicSha256Row");
        const shaText = document.getElementById("forensicSha256Text");

        const refId = apiResult.correlationId || "";
        refEl.textContent = refId || "Sin referencia";
        copyBtn.classList.toggle("hidden", !refId);

        const sha256 = apiResult.data && apiResult.data.forensics && apiResult.data.forensics.fileSha256;
        if (sha256) {
            shaText.textContent = sha256;
            shaRow.classList.remove("hidden");
        } else {
            shaText.textContent = "—";
            shaRow.classList.add("hidden");
        }

        jsonEl.textContent = JSON.stringify(apiResult.data || {}, null, 2);
    }

    function renderOutcome(apiResult, hooks = {}) {
        document.getElementById("emptyResultState").classList.add("hidden");
        document.getElementById("activeResultState").classList.remove("hidden");

        const forensicsCard = document.getElementById("forensicsCard");
        const errorsSection = document.getElementById("errorsSection");
        const errorsBody = document.getElementById("errorsTableBody");
        const errorCountEl = document.getElementById("errorCountText");
        const warningsSection = document.getElementById("warningsSection");
        const warningsBody = document.getElementById("warningsTableBody");
        const warningCountEl = document.getElementById("warningCountText");

        forensicsCard.classList.add("hidden");
        errorsSection.classList.add("hidden");
        warningsSection.classList.add("hidden");
        errorsBody.innerHTML = "";
        warningsBody.innerHTML = "";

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
                errorCountEl.textContent = String(errors.length);
                errorsSection.classList.remove("hidden");
                renderFindings(errors, errorsBody);
                applyFieldErrors(errors);
            }

            if (warnings.length > 0) {
                warningCountEl.textContent = String(warnings.length);
                warningsSection.classList.remove("hidden");
                renderFindings(warnings, warningsBody);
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
