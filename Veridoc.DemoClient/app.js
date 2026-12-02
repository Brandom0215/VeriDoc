/**
 * ============================================================================
 * VeriDoc — Cliente Web Desacoplado (v2.0)
 * ============================================================================
 * Responsabilidad exclusiva de presentación:
 * - Capturar archivos (PDF/JPG/PNG) y datos estructurados del usuario.
 * - Aplicar únicamente límites básicos de interfaz (<= 10 MB y extensión).
 * - Enviar solicitudes HTTP (JSON o multipart/form-data) a Veridoc.API.
 * - Renderizar el diagnóstico, análisis forense, errores e historial sin
 *   duplicar ninguna regla de negocio en el navegador.
 */

"use strict";

const MAX_FILE_SIZE_BYTES = 10 * 1024 * 1024; // 10 MB (límite de interfaz)
const ALLOWED_MIME_TYPES = new Set(["application/pdf", "image/jpeg", "image/png"]);
const ALLOWED_EXTENSIONS = new Set([".pdf", ".jpg", ".jpeg", ".png"]);

const DOCUMENT_SCHEMAS = {
    cedula_identidad: [
        { name: "numeroCedula", label: "Número de cédula", type: "text", placeholder: "8-888-8888" },
        { name: "nombreCompleto", label: "Nombre completo", type: "text", placeholder: "Juan Carlos Pérez" },
        { name: "fechaNacimiento", label: "Fecha de nacimiento", type: "text", placeholder: "1995-05-15" },
        { name: "fechaExpedicion", label: "Fecha de expedición", type: "text", placeholder: "2022-06-01" },
        { name: "fechaExpiracion", label: "Fecha de expiración", type: "text", placeholder: "2032-06-01" },
        { name: "nacionalidad", label: "Nacionalidad", type: "text", placeholder: "Panameña" }
    ],
    factura_comercial: [
        { name: "numeroFactura", label: "Número de factura", type: "text", placeholder: "FAC-0001" },
        { name: "rucEmisor", label: "RUC del emisor", type: "text", placeholder: "1556789-1-700123" },
        { name: "nombreCliente", label: "Nombre del cliente", type: "text", placeholder: "Distribuidora Istmeña S.A." },
        { name: "fechaEmision", label: "Fecha de emisión", type: "text", placeholder: "2026-02-01" },
        { name: "fechaVencimiento", label: "Fecha de vencimiento", type: "text", placeholder: "2026-03-01" },
        { name: "subtotal", label: "Subtotal", type: "number", step: "0.01", placeholder: "100.00" },
        { name: "itbms", label: "ITBMS", type: "number", step: "0.01", placeholder: "7.00" },
        { name: "total", label: "Total", type: "number", step: "0.01", placeholder: "107.00" },
        { name: "moneda", label: "Moneda", type: "text", placeholder: "USD" }
    ]
};

const PRESET_CASES = {
    cedula_valida: {
        documentType: "cedula_identidad",
        document: {
            numeroCedula: "8-888-8888",
            nombreCompleto: "Juan Carlos Pérez Gómez",
            fechaNacimiento: "1995-05-15",
            fechaExpedicion: "2022-06-01",
            fechaExpiracion: "2032-06-01",
            nacionalidad: "Panameña"
        }
    },
    cedula_invalida: {
        documentType: "cedula_identidad",
        document: {
            numeroCedula: "99-ABC-123",
            nombreCompleto: "Ana López",
            fechaNacimiento: "2012-08-20",
            fechaExpedicion: "2024-01-10",
            fechaExpiracion: "2023-01-10",
            nacionalidad: "Panameña"
        }
    },
    factura_valida: {
        documentType: "factura_comercial",
        document: {
            numeroFactura: "FAC-0001",
            rucEmisor: "1556789-1-700123",
            nombreCliente: "Distribuidora Istmeña S.A.",
            fechaEmision: "2026-02-01",
            fechaVencimiento: "2026-03-01",
            subtotal: 100.00,
            itbms: 7.00,
            total: 107.00,
            moneda: "USD"
        }
    },
    factura_invalida: {
        documentType: "factura_comercial",
        document: {
            numeroFactura: "0001",
            rucEmisor: "RUC_INVALIDO",
            nombreCliente: "Distribuidora Istmeña S.A.",
            fechaEmision: "2026-03-10",
            fechaVencimiento: "2026-02-01",
            subtotal: 100.00,
            itbms: 12.00,
            total: 120.00,
            moneda: "EUR"
        }
    }
};

// Estado de la interfaz
let currentDocType = "cedula_identidad";
let currentEditMode = "form";
const attachedFiles = {
    front: null,
    back: null,
    invoice: null
};
const previewObjectUrls = {
    front: null,
    back: null,
    invoice: null
};

// Referencias DOM
const apiBaseUrlInput = document.getElementById("apiBaseUrl");
const apiKeyInput = document.getElementById("apiKeyInput");
const settingsPopover = document.getElementById("settingsPopover");
const btnToggleSettings = document.getElementById("btnToggleSettings");
const presetSelect = document.getElementById("presetSelect");

const cedulaUploadGrid = document.getElementById("cedulaUploadGrid");
const facturaUploadGrid = document.getElementById("facturaUploadGrid");
const fileValidationMsg = document.getElementById("fileValidationMsg");

const dynamicFormContainer = document.getElementById("dynamicFormContainer");
const rawJsonContainer = document.getElementById("rawJsonContainer");
const rawJsonTextarea = document.getElementById("rawJsonTextarea");
const tabFormMode = document.getElementById("tabFormMode");
const tabJsonMode = document.getElementById("tabJsonMode");
const btnValidate = document.getElementById("btnValidate");

function getCleanApiBaseUrl() {
    return (apiBaseUrlInput.value || "").trim().replace(/\/+$/, "");
}

function formatFileSize(bytes) {
    if (bytes < 1024) return `${bytes} B`;
    if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

function getFileExtension(filename) {
    const idx = filename.lastIndexOf(".");
    return idx >= 0 ? filename.slice(idx).toLowerCase() : "";
}

function showFileError(message) {
    if (!message) {
        fileValidationMsg.textContent = "";
        fileValidationMsg.classList.add("hidden");
        return;
    }
    fileValidationMsg.textContent = message;
    fileValidationMsg.classList.remove("hidden");
}

// ============================================================================
// Navegación entre vistas (Validar / Historial / Reglas)
// ============================================================================

function switchMainView(viewName) {
    document.querySelectorAll(".nav-tab").forEach((btn) => {
        btn.classList.toggle("active", btn.dataset.view === viewName);
    });

    document.getElementById("viewValidate").classList.toggle("hidden", viewName !== "validate");
    document.getElementById("viewHistory").classList.toggle("hidden", viewName !== "history");
    document.getElementById("viewRules").classList.toggle("hidden", viewName !== "rules");

    if (viewName === "history") {
        loadValidationHistory();
    } else if (viewName === "rules") {
        loadRulesCatalog();
    }
}

// ============================================================================
// Selección de tipo de documento y renderizado de campos
// ============================================================================

function selectDocumentType(docType, initialData = {}) {
    currentDocType = docType;
    showFileError("");

    document.querySelectorAll(".seg-btn").forEach((btn) => {
        const isActive = btn.dataset.docType === docType;
        btn.classList.toggle("active", isActive);
        btn.setAttribute("aria-selected", String(isActive));
    });

    cedulaUploadGrid.classList.toggle("hidden", docType !== "cedula_identidad");
    facturaUploadGrid.classList.toggle("hidden", docType !== "factura_comercial");

    renderFormFields(docType, initialData);
}

function renderFormFields(docType, initialData = {}) {
    dynamicFormContainer.innerHTML = "";
    const fields = DOCUMENT_SCHEMAS[docType] || [];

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
        input.placeholder = field.placeholder || "";

        if (Object.prototype.hasOwnProperty.call(initialData, field.name) && initialData[field.name] !== null) {
            input.value = initialData[field.name];
        }

        input.addEventListener("input", syncFormToRawJson);

        wrapper.appendChild(label);
        wrapper.appendChild(input);
        dynamicFormContainer.appendChild(wrapper);
    });

    syncFormToRawJson();
}

function syncFormToRawJson() {
    const fields = DOCUMENT_SCHEMAS[currentDocType] || [];
    const documentObj = {};

    fields.forEach((field) => {
        const inputEl = document.getElementById(`field_${field.name}`);
        if (!inputEl) return;

        const rawVal = inputEl.value;
        if (field.type === "number") {
            documentObj[field.name] = rawVal === "" ? null : Number(rawVal);
        } else {
            documentObj[field.name] = rawVal;
        }
    });

    rawJsonTextarea.value = JSON.stringify(
        { documentType: currentDocType, document: documentObj },
        null,
        2
    );
}

function switchEditMode(mode) {
    currentEditMode = mode;
    const isForm = mode === "form";
    tabFormMode.classList.toggle("active", isForm);
    tabFormMode.setAttribute("aria-selected", String(isForm));
    tabJsonMode.classList.toggle("active", !isForm);
    tabJsonMode.setAttribute("aria-selected", String(!isForm));

    dynamicFormContainer.classList.toggle("hidden", !isForm);
    rawJsonContainer.classList.toggle("hidden", isForm);
}

function applyExtractedDocumentToForm(extractedDoc) {
    const fields = DOCUMENT_SCHEMAS[currentDocType] || [];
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

    if (updatedAny) {
        syncFormToRawJson();
    }
}

function clearFieldErrorHighlights() {
    dynamicFormContainer.querySelectorAll("input").forEach((inp) => inp.classList.remove("input-invalid"));
}

// ============================================================================
// Manejo de Carga de Archivos (Drag & Drop + Vista Previa Local)
// ============================================================================

function getSlotElements(slot) {
    const cap = slot.charAt(0).toUpperCase() + slot.slice(1);
    return {
        zone: document.getElementById(`dropzone${cap}`),
        input: document.getElementById(`fileInput${cap}`),
        empty: document.getElementById(`empty${cap}`),
        preview: document.getElementById(`preview${cap}`)
    };
}

function clearFileSlot(slot) {
    attachedFiles[slot] = null;
    if (previewObjectUrls[slot]) {
        URL.revokeObjectURL(previewObjectUrls[slot]);
        previewObjectUrls[slot] = null;
    }

    const { zone, input, empty, preview } = getSlotElements(slot);
    input.value = "";
    preview.innerHTML = "";
    preview.classList.add("hidden");
    empty.classList.remove("hidden");
    zone.classList.remove("has-file");
}

function assignFileToSlot(slot, file) {
    showFileError("");
    if (!file) return;

    const ext = getFileExtension(file.name);
    const isAllowedType = ALLOWED_MIME_TYPES.has(file.type) || ALLOWED_EXTENSIONS.has(ext);
    if (!isAllowedType) {
        showFileError("Formato no permitido. Adjunta un archivo PDF, JPG o PNG.");
        return;
    }

    if (file.size > MAX_FILE_SIZE_BYTES) {
        showFileError(`El archivo supera el límite de 10 MB (${formatFileSize(file.size)}).`);
        return;
    }

    clearFileSlot(slot);
    attachedFiles[slot] = file;

    const { zone, empty, preview } = getSlotElements(slot);
    empty.classList.add("hidden");
    preview.classList.remove("hidden");
    zone.classList.add("has-file");

    if (file.type === "application/pdf" || ext === ".pdf") {
        const pdfBadge = document.createElement("div");
        pdfBadge.className = "preview-pdf-badge";
        pdfBadge.textContent = "PDF";
        preview.appendChild(pdfBadge);
    } else {
        const url = URL.createObjectURL(file);
        previewObjectUrls[slot] = url;
        const img = document.createElement("img");
        img.className = "preview-thumb";
        img.src = url;
        img.alt = "Vista previa del documento";
        preview.appendChild(img);
    }

    const meta = document.createElement("div");
    meta.className = "preview-meta";

    const nameEl = document.createElement("span");
    nameEl.className = "preview-name";
    nameEl.textContent = file.name;
    nameEl.title = file.name;

    const sizeEl = document.createElement("span");
    sizeEl.className = "preview-size";
    sizeEl.textContent = formatFileSize(file.size);

    meta.appendChild(nameEl);
    meta.appendChild(sizeEl);
    preview.appendChild(meta);

    const removeBtn = document.createElement("button");
    removeBtn.type = "button";
    removeBtn.className = "preview-remove";
    removeBtn.title = "Quitar archivo";
    removeBtn.textContent = "×";
    removeBtn.addEventListener("click", (e) => {
        e.stopPropagation();
        clearFileSlot(slot);
    });
    preview.appendChild(removeBtn);
}

function bindDropzone(slot) {
    const { zone, input } = getSlotElements(slot);

    zone.addEventListener("click", (e) => {
        if (e.target.closest(".preview-remove")) return;
        input.click();
    });

    zone.addEventListener("keydown", (e) => {
        if (e.key === "Enter" || e.key === " ") {
            e.preventDefault();
            input.click();
        }
    });

    input.addEventListener("change", () => {
        if (input.files && input.files[0]) {
            assignFileToSlot(slot, input.files[0]);
        }
    });

    ["dragenter", "dragover"].forEach((evt) => {
        zone.addEventListener(evt, (e) => {
            e.preventDefault();
            zone.classList.add("drag-over");
        });
    });

    ["dragleave", "drop"].forEach((evt) => {
        zone.addEventListener(evt, (e) => {
            e.preventDefault();
            zone.classList.remove("drag-over");
        });
    });

    zone.addEventListener("drop", (e) => {
        const droppedFile = e.dataTransfer?.files?.[0];
        if (droppedFile) {
            assignFileToSlot(slot, droppedFile);
        }
    });
}

function hasAttachedFilesForCurrentDoc() {
    if (currentDocType === "cedula_identidad") {
        return Boolean(attachedFiles.front || attachedFiles.back);
    }
    return Boolean(attachedFiles.invoice);
}

// ============================================================================
// Comunicación HTTP con Veridoc.API
// ============================================================================

async function checkApiHealth() {
    const indicator = document.getElementById("healthIndicator");
    const text = document.getElementById("healthText");
    const baseUrl = getCleanApiBaseUrl();

    try {
        const response = await fetch(`${baseUrl}/api/health`, { method: "GET" });
        if (response.ok) {
            indicator.className = "status-dot dot-online";
            text.textContent = "API conectada";
        } else {
            indicator.className = "status-dot dot-offline";
            text.textContent = `HTTP ${response.status}`;
        }
    } catch {
        indicator.className = "status-dot dot-offline";
        text.textContent = "Sin conexión";
    }
}

async function sendValidationRequest() {
    clearFieldErrorHighlights();
    showFileError("");

    const baseUrl = getCleanApiBaseUrl();
    const apiKey = apiKeyInput.value.trim();

    if (currentEditMode === "form") {
        syncFormToRawJson();
    }

    const useMultipart = hasAttachedFilesForCurrentDoc();
    const startTime = performance.now();

    btnValidate.disabled = true;
    btnValidate.textContent = useMultipart ? "Analizando archivo..." : "Validando...";

    try {
        const headers = {};
        if (apiKey !== "") {
            headers["X-Api-Key"] = apiKey;
        }

        let response;
        if (useMultipart) {
            const formData = new FormData();
            formData.append("documentType", currentDocType);
            formData.append("documentJson", rawJsonTextarea.value);

            if (currentDocType === "cedula_identidad") {
                if (attachedFiles.front) formData.append("file", attachedFiles.front);
                if (attachedFiles.back) formData.append("backFile", attachedFiles.back);
            } else if (attachedFiles.invoice) {
                formData.append("file", attachedFiles.invoice);
            }

            response = await fetch(`${baseUrl}/api/validations/with-file`, {
                method: "POST",
                headers,
                body: formData
            });
        } else {
            headers["Content-Type"] = "application/json";
            response = await fetch(`${baseUrl}/api/validations`, {
                method: "POST",
                headers,
                body: rawJsonTextarea.value
            });
        }

        const elapsedMs = Math.round(performance.now() - startTime);
        const correlationId = response.headers.get("X-Correlation-Id") || "-";

        let responseData = {};
        try {
            responseData = await response.json();
        } catch {
            responseData = {
                errorCode: response.status === 404 && useMultipart ? "ENDPOINT_PENDING_PHASE_2" : "NON_JSON_RESPONSE",
                message: response.status === 404 && useMultipart
                    ? "El endpoint /api/validations/with-file se habilitará en la Fase 2 del backend. Quita el archivo para validar solo los datos JSON."
                    : "El servidor no devolvió un cuerpo JSON."
            };
        }

        renderApiResponse(response.status, correlationId, elapsedMs, responseData);
    } catch (networkError) {
        renderNetworkFailure(networkError);
    } finally {
        btnValidate.disabled = false;
        btnValidate.textContent = "Validar documento";
    }
}

function renderApiResponse(statusCode, correlationId, elapsedMs, data) {
    document.getElementById("emptyResultState").classList.add("hidden");
    document.getElementById("activeResultState").classList.remove("hidden");

    const httpStatusBadge = document.getElementById("httpStatusBadge");
    const elapsedTimeText = document.getElementById("elapsedTimeText");
    const correlationIdText = document.getElementById("correlationIdText");
    const resultCard = document.getElementById("resultSummaryCard");
    const verdictBadge = document.getElementById("verdictBadge");
    const resultTitle = document.getElementById("resultTitle");
    const resultDesc = document.getElementById("resultDescription");

    const forensicsCard = document.getElementById("forensicsCard");
    const errorsSection = document.getElementById("errorsSection");
    const errorsTableBody = document.getElementById("errorsTableBody");
    const errorCountText = document.getElementById("errorCountText");
    const warningsSection = document.getElementById("warningsSection");
    const warningsTableBody = document.getElementById("warningsTableBody");
    const warningCountText = document.getElementById("warningCountText");
    const responseJsonViewer = document.getElementById("responseJsonViewer");

    httpStatusBadge.textContent = `HTTP ${statusCode}`;
    elapsedTimeText.textContent = `${elapsedMs} ms`;
    correlationIdText.textContent = data.correlationId || correlationId;
    responseJsonViewer.textContent = JSON.stringify(data, null, 2);

    errorsTableBody.innerHTML = "";
    warningsTableBody.innerHTML = "";
    forensicsCard.classList.add("hidden");
    errorsSection.classList.add("hidden");
    warningsSection.classList.add("hidden");

    if (statusCode === 200 && typeof data.isValid === "boolean") {
        const errors = Array.isArray(data.errors) ? data.errors : [];
        const warnings = Array.isArray(data.warnings) ? data.warnings : [];

        if (data.isValid && warnings.length === 0) {
            resultCard.className = "verdict-card state-valid";
            verdictBadge.textContent = "Aprobado";
            resultTitle.textContent = "Documento válido";
            resultDesc.textContent = "Cumple todas las reglas configuradas sin hallazgos.";
        } else if (data.isValid && warnings.length > 0) {
            resultCard.className = "verdict-card state-warn";
            verdictBadge.textContent = "Revisión sugerida";
            resultTitle.textContent = "Válido con alertas forenses";
            resultDesc.textContent = `Reglas de negocio aprobadas, pero se detectaron ${warnings.length} alerta(s) forense(s).`;
        } else {
            resultCard.className = "verdict-card state-invalid";
            verdictBadge.textContent = "Rechazado";
            resultTitle.textContent = "Documento no válido";
            resultDesc.textContent = `Se detectaron ${errors.length} incumplimiento(s) en la evaluación.`;
        }

        // Si el backend extrajo campos automáticamente desde PDF nativo, autocompletar formulario
        if (data.extractedDocument && typeof data.extractedDocument === "object") {
            applyExtractedDocumentToForm(data.extractedDocument);
        }

        // Renderizar bloque forense v2.0 solo si el servidor lo envía
        if (data.forensics || typeof data.riskScore === "number") {
            renderForensicsBlock(data.riskLevel, data.riskScore, data.forensics);
        }

        if (errors.length > 0) {
            errorCountText.textContent = String(errors.length);
            errorsSection.classList.remove("hidden");
            renderFindingsRows(errors, errorsTableBody, true);
        }

        if (warnings.length > 0) {
            warningCountText.textContent = String(warnings.length);
            warningsSection.classList.remove("hidden");
            renderFindingsRows(warnings, warningsTableBody, false);
        }
        return;
    }

    // Error de protocolo / seguridad / técnico (400, 401, 413, 415, 429, 500)
    resultCard.className = "verdict-card state-warn";
    verdictBadge.textContent = data.errorCode || `HTTP ${statusCode}`;
    resultTitle.textContent = "Solicitud no procesada";
    resultDesc.textContent = data.message || "La solicitud fue rechazada por el servidor.";
}

function renderForensicsBlock(riskLevel, riskScore, forensics) {
    const card = document.getElementById("forensicsCard");
    const badge = document.getElementById("riskBadge");
    const bar = document.getElementById("riskBarFill");
    const softwareEl = document.getElementById("forensicSoftware");
    const crossEl = document.getElementById("forensicCrossCheck");
    const shaEl = document.getElementById("forensicSha256");

    const score = typeof riskScore === "number" ? Math.max(0, Math.min(100, riskScore)) : 0;
    const level = (riskLevel || "Low").toLowerCase();

    const labels = { low: "Riesgo bajo", medium: "Riesgo medio", high: "Riesgo alto" };
    badge.textContent = `${labels[level] || "Riesgo"} · ${score}/100`;
    badge.className = `risk-badge risk-${level}`;

    bar.style.width = `${score}%`;
    bar.className = `risk-bar-fill ${level === "medium" ? "fill-medium" : level === "high" ? "fill-high" : ""}`;

    softwareEl.textContent = forensics?.detectedSoftware || "Sin software de edición";
    const decodedSources = [];
    if (forensics?.qrDecoded) decodedSources.push("QR");
    if (forensics?.mrzDecoded) decodedSources.push("MRZ");
    const sourcePrefix = decodedSources.length > 0 ? `${decodedSources.join(" + ")} · ` : "";

    if (forensics && typeof forensics.crossCheckMatched === "boolean") {
        crossEl.textContent = `${sourcePrefix}${forensics.crossCheckMatched ? "Coincide" : "Discrepancia detectada"}`;
    } else if (decodedSources.length > 0) {
        crossEl.textContent = `${decodedSources.join(" + ")} decodificado`;
    } else {
        crossEl.textContent = "No aplica";
    }

    shaEl.textContent = forensics?.fileSha256 || "—";
    card.classList.remove("hidden");
}

function renderFindingsRows(items, tbody, highlightInputs) {
    items.forEach((item) => {
        const tr = document.createElement("tr");

        const tdField = document.createElement("td");
        const codeField = document.createElement("code");
        codeField.textContent = item.field || "-";
        tdField.appendChild(codeField);

        const tdCode = document.createElement("td");
        const codeRule = document.createElement("code");
        codeRule.textContent = item.code || "-";
        tdCode.appendChild(codeRule);

        const tdMsg = document.createElement("td");
        tdMsg.textContent = item.message || "-";

        tr.appendChild(tdField);
        tr.appendChild(tdCode);
        tr.appendChild(tdMsg);
        tbody.appendChild(tr);

        if (highlightInputs && item.field) {
            const inputEl = document.getElementById(`field_${item.field}`);
            if (inputEl) inputEl.classList.add("input-invalid");
        }
    });
}

function renderNetworkFailure(error) {
    document.getElementById("emptyResultState").classList.add("hidden");
    document.getElementById("activeResultState").classList.remove("hidden");
    document.getElementById("forensicsCard").classList.add("hidden");
    document.getElementById("errorsSection").classList.add("hidden");
    document.getElementById("warningsSection").classList.add("hidden");

    const resultCard = document.getElementById("resultSummaryCard");
    resultCard.className = "verdict-card state-invalid";
    document.getElementById("verdictBadge").textContent = "Sin conexión";
    document.getElementById("httpStatusBadge").textContent = "Red";
    document.getElementById("elapsedTimeText").textContent = "—";
    document.getElementById("correlationIdText").textContent = "—";
    document.getElementById("resultTitle").textContent = "No se pudo conectar con VeriDoc API";
    document.getElementById("resultDescription").textContent = `Verifica que el servidor esté ejecutándose en ${getCleanApiBaseUrl()}. (${error.message})`;
    document.getElementById("responseJsonViewer").textContent = "{}";
}

// ============================================================================
// Vistas Secundarias: Historial y Catálogo de Reglas
// ============================================================================

async function loadValidationHistory() {
    const container = document.getElementById("historyContent");
    container.innerHTML = '<p class="empty-note">Cargando historial...</p>';

    try {
        const response = await fetch(`${getCleanApiBaseUrl()}/api/validations/history?limit=20`, {
            headers: { "X-Api-Key": apiKeyInput.value.trim() }
        });
        const data = await response.json();

        if (!response.ok) {
            container.innerHTML = "";
            const p = document.createElement("p");
            p.className = "empty-note";
            p.textContent = data.message || `Error HTTP ${response.status}`;
            container.appendChild(p);
            return;
        }

        if (!Array.isArray(data) || data.length === 0) {
            container.innerHTML = '<p class="empty-note">Aún no hay validaciones registradas.</p>';
            return;
        }

        const tableBox = document.createElement("div");
        tableBox.className = "table-box";
        const table = document.createElement("table");
        table.className = "clean-table";

        table.innerHTML = `
            <thead>
                <tr>
                    <th>ID</th>
                    <th>Documento</th>
                    <th>Estado</th>
                    <th>Errores</th>
                    <th>Fecha UTC</th>
                    <th>Correlation ID</th>
                </tr>
            </thead>
        `;

        const tbody = document.createElement("tbody");
        data.forEach((item) => {
            const tr = document.createElement("tr");

            const tdId = document.createElement("td");
            tdId.textContent = `#${item.id}`;

            const tdType = document.createElement("td");
            const typeCode = document.createElement("code");
            typeCode.textContent = item.documentType;
            tdType.appendChild(typeCode);

            const tdStatus = document.createElement("td");
            const badge = document.createElement("span");
            badge.className = `status-tag ${item.isValid ? "tag-ok" : "tag-err"}`;
            badge.textContent = item.isValid ? "Válido" : "Inválido";
            tdStatus.appendChild(badge);

            const tdCount = document.createElement("td");
            tdCount.textContent = String(item.errorCount ?? 0);

            const tdDate = document.createElement("td");
            tdDate.textContent = new Date(item.validatedAtUtc).toLocaleString();

            const tdCorr = document.createElement("td");
            const corrCode = document.createElement("code");
            corrCode.textContent = item.correlationId;
            tdCorr.appendChild(corrCode);

            tr.append(tdId, tdType, tdStatus, tdCount, tdDate, tdCorr);
            tbody.appendChild(tr);
        });

        table.appendChild(tbody);
        tableBox.appendChild(table);
        container.innerHTML = "";
        container.appendChild(tableBox);
    } catch (err) {
        container.innerHTML = "";
        const p = document.createElement("p");
        p.className = "empty-note";
        p.textContent = `No se pudo consultar el historial: ${err.message}`;
        container.appendChild(p);
    }
}

async function loadRulesCatalog() {
    const container = document.getElementById("catalogContent");
    container.innerHTML = '<p class="empty-note">Cargando catálogo de reglas...</p>';

    try {
        const response = await fetch(`${getCleanApiBaseUrl()}/api/validations/document-types`, {
            headers: { "X-Api-Key": apiKeyInput.value.trim() }
        });
        const data = await response.json();

        if (!response.ok) {
            container.innerHTML = "";
            const p = document.createElement("p");
            p.className = "empty-note";
            p.textContent = data.message || `Error HTTP ${response.status}`;
            container.appendChild(p);
            return;
        }

        const grid = document.createElement("div");
        grid.className = "rules-grid";

        data.forEach((docType) => {
            const card = document.createElement("div");
            card.className = "rule-group-card";

            const title = document.createElement("h3");
            title.textContent = `${docType.displayName} (${docType.rules.length} reglas)`;
            card.appendChild(title);

            const ul = document.createElement("ul");
            ul.className = "rule-list";

            docType.rules.forEach((rule) => {
                const li = document.createElement("li");
                const code = document.createElement("code");
                code.textContent = rule.code;
                const desc = document.createElement("p");
                desc.textContent = rule.description;
                li.append(code, desc);
                ul.appendChild(li);
            });

            card.appendChild(ul);
            grid.appendChild(card);
        });

        container.innerHTML = "";
        container.appendChild(grid);
    } catch (err) {
        container.innerHTML = "";
        const p = document.createElement("p");
        p.className = "empty-note";
        p.textContent = `No se pudo cargar el catálogo: ${err.message}`;
        container.appendChild(p);
    }
}

// ============================================================================
// Inicialización
// ============================================================================

document.addEventListener("DOMContentLoaded", () => {
    selectDocumentType("cedula_identidad");
    bindDropzone("front");
    bindDropzone("back");
    bindDropzone("invoice");
    checkApiHealth();

    // Navegación principal
    document.querySelectorAll(".nav-tab").forEach((btn) => {
        btn.addEventListener("click", () => switchMainView(btn.dataset.view));
    });

    // Selector de tipo de documento
    document.querySelectorAll(".seg-btn").forEach((btn) => {
        btn.addEventListener("click", () => {
            clearFieldErrorHighlights();
            selectDocumentType(btn.dataset.docType);
        });
    });

    // Pestañas Formulario / JSON
    tabFormMode.addEventListener("click", () => switchEditMode("form"));
    tabJsonMode.addEventListener("click", () => switchEditMode("json"));

    // Menú discreto de ejemplos rápidos
    presetSelect.addEventListener("change", () => {
        const key = presetSelect.value;
        presetSelect.value = "";
        if (!key) return;

        clearFieldErrorHighlights();
        if (key === "json_malformado") {
            switchEditMode("json");
            rawJsonTextarea.value = '{\n  "documentType": "cedula_identidad",\n  "document": {\n    "numeroCedula": "8-888-8888"\n  /* JSON sin cierre */';
            return;
        }

        const preset = PRESET_CASES[key];
        if (preset) {
            selectDocumentType(preset.documentType, preset.document);
            switchEditMode("form");
        }
    });

    // Botón limpiar
    document.getElementById("btnClearForm").addEventListener("click", () => {
        clearFieldErrorHighlights();
        showFileError("");
        clearFileSlot("front");
        clearFileSlot("back");
        clearFileSlot("invoice");
        renderFormFields(currentDocType, {});
        document.getElementById("emptyResultState").classList.remove("hidden");
        document.getElementById("activeResultState").classList.add("hidden");
    });

    // Popover de configuración API
    btnToggleSettings.addEventListener("click", (e) => {
        e.stopPropagation();
        const isOpen = !settingsPopover.classList.contains("hidden");
        settingsPopover.classList.toggle("hidden", isOpen);
        btnToggleSettings.setAttribute("aria-expanded", String(!isOpen));
    });

    document.getElementById("btnCloseSettings").addEventListener("click", () => {
        settingsPopover.classList.add("hidden");
        btnToggleSettings.setAttribute("aria-expanded", "false");
        checkApiHealth();
    });

    document.addEventListener("click", (e) => {
        if (!settingsPopover.classList.contains("hidden") && !e.target.closest(".settings-anchor")) {
            settingsPopover.classList.add("hidden");
            btnToggleSettings.setAttribute("aria-expanded", "false");
        }
    });

    // Acciones
    document.getElementById("btnCheckHealth").addEventListener("click", checkApiHealth);
    btnValidate.addEventListener("click", sendValidationRequest);
    document.getElementById("btnRefreshHistory").addEventListener("click", loadValidationHistory);
    document.getElementById("btnRefreshCatalog").addEventListener("click", loadRulesCatalog);
});
