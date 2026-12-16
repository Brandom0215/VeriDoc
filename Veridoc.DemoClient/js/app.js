// Orquestador principal de VeriDoc DemoClient
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});

    const state = {
        docType: "cedula_identidad",
        editMode: "form",
        apiOnline: null
    };

    const dom = {};

    function cacheDom() {
        dom.apiBaseUrl = document.getElementById("apiBaseUrl");
        dom.apiKey = document.getElementById("apiKeyInput");
        dom.settingsPopover = document.getElementById("settingsPopover");
        dom.btnToggleSettings = document.getElementById("btnToggleSettings");
        dom.offlineBanner = document.getElementById("offlineBanner");
        dom.offlineBannerText = document.getElementById("offlineBannerText");
        dom.healthIndicator = document.getElementById("healthIndicator");
        dom.healthText = document.getElementById("healthText");
        dom.presetSelect = document.getElementById("presetSelect");
        dom.cedulaUploadGrid = document.getElementById("cedulaUploadGrid");
        dom.facturaUploadGrid = document.getElementById("facturaUploadGrid");
        dom.dynamicForm = document.getElementById("dynamicFormContainer");
        dom.rawJsonBox = document.getElementById("rawJsonContainer");
        dom.rawJsonText = document.getElementById("rawJsonTextarea");
        dom.tabForm = document.getElementById("tabFormMode");
        dom.tabJson = document.getElementById("tabJsonMode");
        dom.btnValidate = document.getElementById("btnValidate");
        dom.validationModal = document.getElementById("validationModal");
        dom.validationModalTitle = document.getElementById("validationModalTitle");
        dom.validationModalMessage = document.getElementById("validationModalMessage");
        dom.btnCloseModal = document.getElementById("btnCloseModal");
    }

    function openNoticeModal(title, message) {
        dom.validationModalTitle.textContent = title;
        dom.validationModalMessage.textContent = message;
        dom.validationModal.classList.remove("hidden");
        dom.btnCloseModal.focus();
    }

    function closeNoticeModal() {
        dom.validationModal.classList.add("hidden");
    }

    function hasAnyValidationInput() {
        if (VeriDoc.uploadUi.hasFilesForDoc(state.docType)) return true;

        if (state.editMode === "form") {
            const fields = VeriDoc.config.DOCUMENT_SCHEMAS[state.docType] || [];
            return fields.some((field) => {
                const inputEl = document.getElementById(`field_${field.name}`);
                return Boolean(inputEl && inputEl.value.trim() !== "");
            });
        }

        const raw = dom.rawJsonText.value.trim();
        if (!raw) return false;

        try {
            const parsed = JSON.parse(raw);
            const target = parsed && typeof parsed.document === "object" && parsed.document !== null
                ? parsed.document
                : parsed;
            if (!target || typeof target !== "object") return false;
            return Object.values(target).some((v) => v !== null && v !== undefined && String(v).trim() !== "");
        } catch {
            // Permite probar envíos con JSON malformado en modo Avanzado
            return true;
        }
    }

    function openSettings() {
        dom.settingsPopover.classList.remove("hidden");
        dom.btnToggleSettings.setAttribute("aria-expanded", "true");
        dom.apiKey.focus();
    }

    function closeSettings() {
        dom.settingsPopover.classList.add("hidden");
        dom.btnToggleSettings.setAttribute("aria-expanded", "false");
    }

    function setConnectionStatus(online, reasonMessage) {
        const wasOffline = state.apiOnline === false;
        state.apiOnline = online;

        dom.healthIndicator.className = `status-dot ${online ? "dot-online" : "dot-offline"}`;
        dom.healthText.textContent = online ? "Conectado" : "Sin conexión";

        if (online) {
            dom.offlineBanner.classList.add("hidden");
            if (wasOffline) {
                VeriDoc.toast.show(VeriDoc.feedbackCatalog.QUICK_MESSAGES.connectionRestored, "success");
            }
            return;
        }

        dom.offlineBannerText.textContent =
            reasonMessage || "No hay conexión con el servidor en este momento.";
        dom.offlineBanner.classList.remove("hidden");
    }

    async function checkApiHealth() {
        dom.healthIndicator.className = "status-dot dot-neutral";
        dom.healthText.textContent = "Verificando...";

        const result = await VeriDoc.apiClient.request(dom.apiBaseUrl.value, "/api/health", {
            timeoutMs: VeriDoc.config.LIMITS.healthTimeoutMs
        });

        if (result.ok) {
            setConnectionStatus(true);
            return;
        }

        const fb = VeriDoc.feedbackResolver.resolveErrorFeedback(result.status, result.data);
        setConnectionStatus(false, fb.message);
    }

    function switchMainView(viewName) {
        document.querySelectorAll(".nav-tab").forEach((btn) => {
            btn.classList.toggle("active", btn.dataset.view === viewName);
        });

        document.getElementById("viewValidate").classList.toggle("hidden", viewName !== "validate");
        document.getElementById("viewHistory").classList.toggle("hidden", viewName !== "history");
        document.getElementById("viewRules").classList.toggle("hidden", viewName !== "rules");

        const apiKey = dom.apiKey.value.trim();
        if (viewName === "history") {
            VeriDoc.viewsUi.loadHistory(dom.apiBaseUrl.value, apiKey, { onOpenSettings: openSettings });
        } else if (viewName === "rules") {
            VeriDoc.viewsUi.loadRulesCatalog(dom.apiBaseUrl.value, apiKey, { onOpenSettings: openSettings });
        }
    }

    function selectDocumentType(docType, initialData = {}) {
        state.docType = docType;
        state.preservedQrUrl = initialData && typeof initialData.qrUrl === "string" ? initialData.qrUrl : "";
        VeriDoc.uploadUi.showFileError("");

        document.querySelectorAll(".seg-btn").forEach((btn) => {
            const isActive = btn.dataset.docType === docType;
            btn.classList.toggle("active", isActive);
            btn.setAttribute("aria-selected", String(isActive));
        });

        dom.cedulaUploadGrid.classList.toggle("hidden", docType !== "cedula_identidad");
        dom.facturaUploadGrid.classList.toggle("hidden", docType !== "factura_comercial");
        renderFormFields(docType, initialData);
    }

    function renderFormFields(docType, initialData = {}) {
        dom.dynamicForm.innerHTML = "";
        const fields = VeriDoc.config.DOCUMENT_SCHEMAS[docType] || [];
        const fragment = document.createDocumentFragment();

        fields.forEach((field) => {
            const wrapper = document.createElement("div");
            wrapper.className = "field";

            const label = document.createElement("label");
            label.setAttribute("for", `field_${field.name}`);
            label.textContent = field.label;

            const input = document.createElement("input");
            input.id = `field_${field.name}`;
            input.name = field.name;
            input.type = field.type || "text";
            if (field.step) input.step = field.step;
            if (input.type === "text") {
                input.maxLength = field.maxLength || VeriDoc.config.LIMITS.maxTextLength;
            }
            input.placeholder = field.placeholder || "";

            if (Object.prototype.hasOwnProperty.call(initialData, field.name) && initialData[field.name] !== null) {
                const initialText = String(initialData[field.name]);
                input.value = input.type === "text" ? initialText.slice(0, input.maxLength) : initialText;
            }

            const errorSpan = document.createElement("span");
            errorSpan.id = `error_${field.name}`;
            errorSpan.className = "field-error hidden";

            // Valida en vivo el límite máximo de 30 caracteres y limpia avisos al corregir
            input.addEventListener("input", () => {
                const maxLen = input.type === "text" ? (field.maxLength || VeriDoc.config.LIMITS.maxTextLength) : 0;
                if (maxLen > 0 && input.value.length > maxLen) {
                    input.value = input.value.slice(0, maxLen);
                    input.classList.add("input-invalid");
                    errorSpan.textContent = `Máximo ${maxLen} caracteres permitidos.`;
                    errorSpan.classList.remove("hidden");
                } else {
                    input.classList.remove("input-invalid");
                    errorSpan.textContent = "";
                    errorSpan.classList.add("hidden");
                }
                syncFormToRawJson();
            });

            wrapper.append(label, input, errorSpan);
            fragment.appendChild(wrapper);
        });

        dom.dynamicForm.appendChild(fragment);
        syncFormToRawJson();
    }

    function syncFormToRawJson() {
        const fields = VeriDoc.config.DOCUMENT_SCHEMAS[state.docType] || [];
        const docObj = {};

        fields.forEach((field) => {
            const inputEl = document.getElementById(`field_${field.name}`);
            if (!inputEl) return;

            const rawVal = inputEl.value;
            // Omite campos opcionales vacíos para mantener un payload limpio
            if (field.optional && rawVal.trim() === "") return;

            docObj[field.name] = field.type === "number"
                ? (rawVal === "" ? null : Number(rawVal))
                : rawVal;
        });

        // Conserva qrUrl si fue cargado desde un ejemplo o editor avanzado
        if (state.preservedQrUrl && state.docType === "factura_comercial") {
            docObj.qrUrl = state.preservedQrUrl;
        }

        dom.rawJsonText.value = JSON.stringify({ documentType: state.docType, document: docObj }, null, 2);
    }

    function applyExtractedDocument(extractedDoc) {
        const fields = VeriDoc.config.DOCUMENT_SCHEMAS[state.docType] || [];
        let updatedAny = false;

        fields.forEach((field) => {
            if (!Object.prototype.hasOwnProperty.call(extractedDoc, field.name)) return;
            const val = extractedDoc[field.name];
            if (val === null || val === undefined || val === "") return;

            const inputEl = document.getElementById(`field_${field.name}`);
            if (inputEl) {
                inputEl.value = String(val);
                updatedAny = true;
            }
        });

        if (updatedAny) syncFormToRawJson();
        return updatedAny;
    }

    function switchEditMode(mode) {
        state.editMode = mode;
        const isForm = mode === "form";

        dom.tabForm.classList.toggle("active", isForm);
        dom.tabForm.setAttribute("aria-selected", String(isForm));
        dom.tabJson.classList.toggle("active", !isForm);
        dom.tabJson.setAttribute("aria-selected", String(!isForm));

        dom.dynamicForm.classList.toggle("hidden", !isForm);
        dom.rawJsonBox.classList.toggle("hidden", isForm);
    }

    async function sendValidation() {
        if (!hasAnyValidationInput()) {
            const msg = VeriDoc.feedbackCatalog.QUICK_MESSAGES;
            openNoticeModal(msg.emptySubmissionTitle, msg.emptySubmissionMessage);
            return;
        }

        VeriDoc.resultsUi.clearFieldErrors(dom.dynamicForm);
        VeriDoc.uploadUi.showFileError("");

        if (state.editMode === "form") {
            syncFormToRawJson();
        }

        const useMultipart = VeriDoc.uploadUi.hasFilesForDoc(state.docType);
        const apiKey = dom.apiKey.value.trim();
        const headers = apiKey ? { "X-Api-Key": apiKey } : {};

        dom.btnValidate.disabled = true;
        dom.btnValidate.textContent = useMultipart ? "Revisando archivo..." : "Validando...";

        try {
            let result;
            if (useMultipart) {
                const files = VeriDoc.uploadUi.getFiles();
                const formData = new FormData();
                formData.append("documentType", state.docType);
                formData.append("documentJson", dom.rawJsonText.value);

                if (state.docType === "cedula_identidad") {
                    if (files.front) formData.append("file", files.front);
                    if (files.back) formData.append("backFile", files.back);
                } else if (files.invoice) {
                    formData.append("file", files.invoice);
                }

                result = await VeriDoc.apiClient.request(dom.apiBaseUrl.value, "/api/validations/with-file", {
                    method: "POST",
                    headers,
                    body: formData,
                    timeoutMs: VeriDoc.config.LIMITS.uploadTimeoutMs
                });
            } else {
                headers["Content-Type"] = "application/json";
                result = await VeriDoc.apiClient.request(dom.apiBaseUrl.value, "/api/validations", {
                    method: "POST",
                    headers,
                    body: dom.rawJsonText.value,
                    timeoutMs: VeriDoc.config.LIMITS.requestTimeoutMs
                });
            }

            if (result.status > 0) {
                setConnectionStatus(true);
            } else {
                const fb = VeriDoc.feedbackResolver.resolveErrorFeedback(result.status, result.data);
                setConnectionStatus(false, fb.message);
            }

            VeriDoc.resultsUi.renderOutcome(result, {
                onRetry: sendValidation,
                onOpenSettings: openSettings,
                onExtractedDocument: applyExtractedDocument,
                declaredQrUrl: state.preservedQrUrl
            });
        } finally {
            dom.btnValidate.disabled = false;
            dom.btnValidate.textContent = "Validar documento";
        }
    }

    function bindEvents() {
        document.querySelectorAll(".nav-tab").forEach((btn) => {
            btn.addEventListener("click", () => switchMainView(btn.dataset.view));
        });

        document.querySelectorAll(".seg-btn").forEach((btn) => {
            btn.addEventListener("click", () => {
                VeriDoc.resultsUi.clearFieldErrors(dom.dynamicForm);
                selectDocumentType(btn.dataset.docType);
            });
        });

        dom.tabForm.addEventListener("click", () => switchEditMode("form"));
        dom.tabJson.addEventListener("click", () => switchEditMode("json"));

        dom.presetSelect.addEventListener("change", () => {
            const key = dom.presetSelect.value;
            dom.presetSelect.value = "";
            if (!key) return;

            VeriDoc.resultsUi.clearFieldErrors(dom.dynamicForm);
            if (key === "json_malformado") {
                switchEditMode("json");
                dom.rawJsonText.value = '{\n  "documentType": "cedula_identidad",\n  "document": {\n    "numeroCedula": "8-888-8888"\n  /* ejemplo incompleto */';
                return;
            }

            const preset = VeriDoc.config.PRESET_CASES[key];
            if (preset) {
                selectDocumentType(preset.documentType, preset.document);
                switchEditMode("form");
            }
        });

        document.getElementById("btnClearForm").addEventListener("click", () => {
            state.preservedQrUrl = "";
            VeriDoc.resultsUi.clearFieldErrors(dom.dynamicForm);
            VeriDoc.uploadUi.clearAll();
            renderFormFields(state.docType, {});
            VeriDoc.resultsUi.resetPanel();
            VeriDoc.toast.show(VeriDoc.feedbackCatalog.QUICK_MESSAGES.formCleared, "info");
        });

        dom.btnToggleSettings.addEventListener("click", (e) => {
            e.stopPropagation();
            const isOpen = !dom.settingsPopover.classList.contains("hidden");
            if (isOpen) closeSettings();
            else openSettings();
        });

        document.getElementById("btnCloseSettings").addEventListener("click", () => {
            closeSettings();
            checkApiHealth();
        });

        document.addEventListener("click", (e) => {
            if (!dom.settingsPopover.classList.contains("hidden") && !e.target.closest(".settings-anchor")) {
                closeSettings();
            }
        });

        document.getElementById("btnCheckHealth").addEventListener("click", checkApiHealth);
        document.getElementById("btnBannerRetry").addEventListener("click", checkApiHealth);
        document.getElementById("btnBannerSettings").addEventListener("click", openSettings);
        dom.btnValidate.addEventListener("click", sendValidation);
        dom.btnCloseModal.addEventListener("click", closeNoticeModal);
        dom.validationModal.addEventListener("click", (e) => {
            if (e.target === dom.validationModal) closeNoticeModal();
        });
        document.addEventListener("keydown", (e) => {
            if (e.key === "Escape" && !dom.validationModal.classList.contains("hidden")) {
                closeNoticeModal();
            }
        });

        document.getElementById("btnRefreshHistory").addEventListener("click", () => {
            VeriDoc.viewsUi.loadHistory(dom.apiBaseUrl.value, dom.apiKey.value.trim(), {
                onOpenSettings: openSettings
            });
        });

        document.getElementById("btnRefreshCatalog").addEventListener("click", () => {
            VeriDoc.viewsUi.loadRulesCatalog(dom.apiBaseUrl.value, dom.apiKey.value.trim(), {
                onOpenSettings: openSettings
            });
        });

        document.getElementById("btnCopyReference").addEventListener("click", async () => {
            const refText = document.getElementById("correlationIdText").textContent;
            if (!refText || refText === "Sin referencia" || !navigator.clipboard) return;
            try {
                await navigator.clipboard.writeText(refText);
                VeriDoc.toast.show(VeriDoc.feedbackCatalog.QUICK_MESSAGES.referenceCopied, "success");
            } catch {
                // Sin acción adicional si el navegador restringe el portapapeles
            }
        });

        // Reacciona cuando vuelve o se pierde internet en el equipo
        window.addEventListener("online", checkApiHealth);
        window.addEventListener("offline", () => {
            setConnectionStatus(false, VeriDoc.feedbackCatalog.ERROR_ENTRIES.OFFLINE.message);
        });
    }

    document.addEventListener("DOMContentLoaded", () => {
        cacheDom();
        selectDocumentType("cedula_identidad");
        VeriDoc.uploadUi.bindDropzone("front");
        VeriDoc.uploadUi.bindDropzone("back");
        VeriDoc.uploadUi.bindDropzone("invoice");
        bindEvents();
        checkApiHealth();
    });
})(window);
