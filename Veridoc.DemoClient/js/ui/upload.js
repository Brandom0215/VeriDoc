// Gestión de carga de archivos (Drag & Drop, vista previa y validaciones básicas de interfaz)
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});

    const attachedFiles = { front: null, back: null, invoice: null };
    const previewUrls = { front: null, back: null, invoice: null };

    function formatFileSize(bytes) {
        if (bytes < 1024) return `${bytes} B`;
        if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
        return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
    }

    function getFileExtension(filename) {
        const idx = filename.lastIndexOf(".");
        return idx >= 0 ? filename.slice(idx).toLowerCase() : "";
    }

    function getSlotElements(slot) {
        const cap = slot.charAt(0).toUpperCase() + slot.slice(1);
        return {
            zone: document.getElementById(`dropzone${cap}`),
            input: document.getElementById(`fileInput${cap}`),
            empty: document.getElementById(`empty${cap}`),
            preview: document.getElementById(`preview${cap}`)
        };
    }

    function showFileError(message) {
        const alertEl = document.getElementById("fileValidationMsg");
        if (!alertEl) return;

        if (!message) {
            alertEl.textContent = "";
            alertEl.classList.add("hidden");
            return;
        }

        alertEl.textContent = message;
        alertEl.classList.remove("hidden");
    }

    // Revisa los primeros 8 bytes para detectar archivos con extensión cambiada
    async function hasValidBinaryHeader(file) {
        if (typeof file.slice !== "function") return true;

        try {
            const buffer = await file.slice(0, 8).arrayBuffer();
            const b = new Uint8Array(buffer);
            if (b.length < 4) return false;

            const isPdf = b[0] === 0x25 && b[1] === 0x50 && b[2] === 0x44 && b[3] === 0x46;
            const isJpg = b[0] === 0xFF && b[1] === 0xD8 && b[2] === 0xFF;
            const isPng =
                b.length >= 8 &&
                b[0] === 0x89 && b[1] === 0x50 && b[2] === 0x4E && b[3] === 0x47 &&
                b[4] === 0x0D && b[5] === 0x0A && b[6] === 0x1A && b[7] === 0x0A;

            return isPdf || isJpg || isPng;
        } catch {
            // Si el navegador no soporta lectura parcial, delega la validación al servidor
            return true;
        }
    }

    function clearSlot(slot, notify = false) {
        const hadFile = Boolean(attachedFiles[slot]);
        attachedFiles[slot] = null;

        if (previewUrls[slot]) {
            URL.revokeObjectURL(previewUrls[slot]);
            previewUrls[slot] = null;
        }

        const { zone, input, empty, preview } = getSlotElements(slot);
        if (!zone) return;

        input.value = "";
        preview.replaceChildren();
        preview.classList.add("hidden");
        empty.classList.remove("hidden");
        zone.classList.remove("has-file");

        if (notify && hadFile) {
            VeriDoc.toast.show(VeriDoc.feedbackCatalog.QUICK_MESSAGES.fileRemoved, "info");
        }
    }

    function clearAll() {
        showFileError("");
        clearSlot("front");
        clearSlot("back");
        clearSlot("invoice");
    }

    async function assignFile(slot, file) {
        const msg = VeriDoc.feedbackCatalog.QUICK_MESSAGES;
        const { LIMITS, ALLOWED_MIME_TYPES, ALLOWED_EXTENSIONS } = VeriDoc.config;

        showFileError("");
        if (!file) return;

        // 1. Archivo vacío (0 bytes)
        if (file.size === 0) {
            showFileError(msg.fileEmpty);
            VeriDoc.toast.show(msg.fileEmpty, "error");
            return;
        }

        // 2. Extensión y tipo MIME básicos
        const ext = getFileExtension(file.name);
        const isAllowedType = ALLOWED_MIME_TYPES.has(file.type) || ALLOWED_EXTENSIONS.has(ext);
        if (!isAllowedType) {
            showFileError(msg.fileFormatInvalid);
            VeriDoc.toast.show(msg.fileFormatInvalid, "error");
            return;
        }

        // 3. Límite de tamaño de interfaz (10 MB)
        if (file.size > LIMITS.maxFileBytes) {
            const text = `${msg.fileTooLarge} (${formatFileSize(file.size)})`;
            showFileError(text);
            VeriDoc.toast.show(msg.fileTooLarge, "error");
            return;
        }

        // 4. Verificación rápida de firma real (PDF/JPG/PNG)
        const validHeader = await hasValidBinaryHeader(file);
        if (!validHeader) {
            showFileError(msg.fileFakeHeader);
            VeriDoc.toast.show(msg.fileFakeHeader, "error");
            return;
        }

        clearSlot(slot);
        attachedFiles[slot] = file;
        renderPreview(slot, file, ext);
        VeriDoc.toast.show(msg.fileAttached, "success");
    }

    function renderPreview(slot, file, ext) {
        const { zone, empty, preview } = getSlotElements(slot);
        empty.classList.add("hidden");
        preview.classList.remove("hidden");
        zone.classList.add("has-file");

        if (file.type === "application/pdf" || ext === ".pdf") {
            const badge = document.createElement("div");
            badge.className = "preview-pdf-badge";
            badge.textContent = "PDF";
            preview.appendChild(badge);
        } else {
            const url = URL.createObjectURL(file);
            previewUrls[slot] = url;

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

        meta.append(nameEl, sizeEl);
        preview.appendChild(meta);

        const removeBtn = document.createElement("button");
        removeBtn.type = "button";
        removeBtn.className = "preview-remove";
        removeBtn.title = "Quitar archivo";
        removeBtn.setAttribute("aria-label", "Quitar archivo");
        removeBtn.textContent = "×";
        removeBtn.addEventListener("click", (e) => {
            e.stopPropagation();
            showFileError("");
            clearSlot(slot, true);
        });
        preview.appendChild(removeBtn);
    }

    function bindDropzone(slot) {
        const { zone, input } = getSlotElements(slot);
        if (!zone || !input) return;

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
                assignFile(slot, input.files[0]);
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
            const files = e.dataTransfer && e.dataTransfer.files;
            if (!files || files.length === 0) return;

            if (files.length > 1) {
                VeriDoc.toast.show(VeriDoc.feedbackCatalog.QUICK_MESSAGES.multipleFilesNotice, "info");
            }
            assignFile(slot, files[0]);
        });
    }

    function hasFilesForDoc(docType) {
        if (docType === "cedula_identidad") {
            return Boolean(attachedFiles.front || attachedFiles.back);
        }
        return Boolean(attachedFiles.invoice);
    }

    function getFiles() {
        return { ...attachedFiles };
    }

    // Libera URLs temporales de vista previa al cerrar o recargar la pestaña
    global.addEventListener("beforeunload", () => {
        Object.keys(previewUrls).forEach((slot) => {
            if (previewUrls[slot]) {
                URL.revokeObjectURL(previewUrls[slot]);
                previewUrls[slot] = null;
            }
        });
    });

    VeriDoc.uploadUi = {
        bindDropzone,
        clearSlot,
        clearAll,
        showFileError,
        hasFilesForDoc,
        getFiles
    };
})(window);
