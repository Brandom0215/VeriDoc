// Vistas secundarias: Historial y Catálogo de reglas con mensajes amigables
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});

    function renderEmptyNote(container, message) {
        const p = document.createElement("p");
        p.className = "empty-note";
        p.textContent = message;
        container.replaceChildren(p);
    }

    function renderErrorBox(container, feedback, onRetry, onOpenSettings) {
        const box = document.createElement("div");
        box.className = `state-message state-msg-${feedback.tone}`;

        const title = document.createElement("strong");
        title.textContent = feedback.title;

        const text = document.createElement("p");
        text.textContent = feedback.message;

        box.append(title, text);

        if (feedback.hint) {
            const hint = document.createElement("p");
            hint.className = "state-hint";
            hint.textContent = feedback.hint;
            box.appendChild(hint);
        }

        const actionHandler = feedback.action === "settings" ? onOpenSettings : onRetry;
        const actionLabel = feedback.action === "settings" ? "Abrir configuración" : "Reintentar";
        if (actionHandler) {
            const btn = document.createElement("button");
            btn.type = "button";
            btn.className = "btn-secondary";
            btn.textContent = actionLabel;
            btn.addEventListener("click", actionHandler);
            box.appendChild(btn);
        }

        container.replaceChildren(box);
    }

    function buildTableHeader(columns) {
        const thead = document.createElement("thead");
        const tr = document.createElement("tr");
        columns.forEach((label) => {
            const th = document.createElement("th");
            th.textContent = label;
            tr.appendChild(th);
        });
        thead.appendChild(tr);
        return thead;
    }

    async function loadHistory(baseUrl, apiKey, callbacks = {}) {
        const container = document.getElementById("historyContent");
        renderEmptyNote(container, "Cargando historial...");

        const headers = apiKey ? { "X-Api-Key": apiKey } : {};
        const result = await VeriDoc.apiClient.request(baseUrl, "/api/validations/history?limit=20", {
            headers,
            timeoutMs: VeriDoc.config.LIMITS.requestTimeoutMs
        });

        if (!result.ok) {
            const fb = VeriDoc.feedbackResolver.resolveErrorFeedback(result.status, result.data);
            renderErrorBox(
                container,
                fb,
                () => loadHistory(baseUrl, apiKey, callbacks),
                callbacks.onOpenSettings
            );
            return;
        }

        const records = result.data;
        if (!Array.isArray(records) || records.length === 0) {
            renderEmptyNote(container, "Todavía no hay validaciones registradas.");
            return;
        }

        const tableBox = document.createElement("div");
        tableBox.className = "table-box";
        const table = document.createElement("table");
        table.className = "clean-table";
        table.appendChild(buildTableHeader(["#", "Documento", "Resultado", "Observaciones", "Fecha"]));

        const tbody = document.createElement("tbody");
        const fragment = document.createDocumentFragment();

        records.forEach((item) => {
            const tr = document.createElement("tr");

            const tdId = document.createElement("td");
            tdId.textContent = String(item.id);

            const tdType = document.createElement("td");
            tdType.textContent = VeriDoc.feedbackResolver.getDocumentLabel(item.documentType);

            const tdStatus = document.createElement("td");
            const badge = document.createElement("span");
            badge.className = `status-tag ${item.isValid ? "tag-ok" : "tag-err"}`;
            badge.textContent = item.isValid ? "Válido" : "No válido";
            tdStatus.appendChild(badge);

            const tdCount = document.createElement("td");
            const totalFindings = (item.errorCount || 0) + (item.warningCount || 0);
            tdCount.textContent = totalFindings === 0 ? "Ninguna" : String(totalFindings);

            const tdDate = document.createElement("td");
            tdDate.textContent = new Date(item.validatedAtUtc).toLocaleString();

            tr.append(tdId, tdType, tdStatus, tdCount, tdDate);
            fragment.appendChild(tr);
        });

        tbody.appendChild(fragment);
        table.appendChild(tbody);
        tableBox.appendChild(table);
        container.replaceChildren(tableBox);
    }

    async function loadRulesCatalog(baseUrl, apiKey, callbacks = {}) {
        const container = document.getElementById("catalogContent");
        renderEmptyNote(container, "Cargando reglas...");

        const headers = apiKey ? { "X-Api-Key": apiKey } : {};
        const result = await VeriDoc.apiClient.request(baseUrl, "/api/validations/document-types", {
            headers,
            timeoutMs: VeriDoc.config.LIMITS.requestTimeoutMs
        });

        if (!result.ok) {
            const fb = VeriDoc.feedbackResolver.resolveErrorFeedback(result.status, result.data);
            renderErrorBox(
                container,
                fb,
                () => loadRulesCatalog(baseUrl, apiKey, callbacks),
                callbacks.onOpenSettings
            );
            return;
        }

        const groups = Array.isArray(result.data) ? result.data : [];
        if (groups.length === 0) {
            renderEmptyNote(container, "No hay reglas disponibles para mostrar.");
            return;
        }

        const grid = document.createElement("div");
        grid.className = "rules-grid";

        groups.forEach((docType) => {
            const card = document.createElement("div");
            card.className = "rule-group-card";

            const title = document.createElement("h3");
            title.textContent = `${docType.displayName} (${docType.rules.length})`;
            card.appendChild(title);

            const ul = document.createElement("ul");
            ul.className = "rule-list";

            docType.rules.forEach((rule) => {
                const li = document.createElement("li");
                const name = document.createElement("strong");
                name.className = "rule-name";
                name.textContent = rule.name || "Verificación";

                const desc = document.createElement("p");
                desc.textContent = rule.description;

                li.append(name, desc);
                ul.appendChild(li);
            });

            card.appendChild(ul);
            grid.appendChild(card);
        });

        container.replaceChildren(grid);
    }

    VeriDoc.viewsUi = {
        loadHistory,
        loadRulesCatalog
    };
})(window);
