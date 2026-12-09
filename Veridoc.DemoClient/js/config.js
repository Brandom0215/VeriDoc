// Configuración compartida de la interfaz (límites, campos y casos de ejemplo)
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});

    const LIMITS = {
        maxFileBytes: 10 * 1024 * 1024, // 10 MB por archivo
        maxTextLength: 30, // Máximo de caracteres en espacios de texto
        healthTimeoutMs: 6000,
        requestTimeoutMs: 15000,
        uploadTimeoutMs: 25000
    };

    const ALLOWED_MIME_TYPES = new Set(["application/pdf", "image/jpeg", "image/png"]);
    const ALLOWED_EXTENSIONS = new Set([".pdf", ".jpg", ".jpeg", ".png"]);

    // Etiquetas amigables para no mostrar nombres internos en la interfaz
    const FIELD_LABELS = {
        numeroCedula: "Número de cédula",
        nombreCompleto: "Nombre completo",
        nombres: "Nombres",
        apellidos: "Apellidos",
        fechaNacimiento: "Fecha de nacimiento",
        fechaExpedicion: "Fecha de expedición",
        fechaExpiracion: "Fecha de expiración",
        nacionalidad: "Nacionalidad",
        numeroFactura: "Número de factura",
        rucEmisor: "RUC del emisor",
        dv: "Dígito verificador",
        nombreCliente: "Nombre del cliente",
        fechaEmision: "Fecha de emisión",
        fechaVencimiento: "Fecha de vencimiento",
        subtotal: "Subtotal",
        itbms: "ITBMS",
        total: "Total",
        moneda: "Moneda",
        cufe: "Código CUFE",
        qrUrl: "Enlace del código QR",
        documentType: "Tipo de documento",
        document: "Datos del documento",
        file: "Archivo adjunto",
        backFile: "Archivo del reverso",
        "file.qr": "Código QR",
        "backFile.qr": "Reverso (QR / lectura)",
        "file.text": "Lectura del PDF",
        "file.metadata": "Archivo adjunto",
        "backFile.metadata": "Archivo del reverso",
        "file.security": "Revisión de seguridad",
        "backFile.security": "Revisión de seguridad",
        "file.content": "Contenido del archivo",
        "backFile.content": "Contenido del reverso",
        mrz: "Zona de lectura del reverso"
    };

    const DOCUMENT_LABELS = {
        cedula_identidad: "Cédula de Identidad",
        factura_comercial: "Factura Comercial"
    };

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
            { name: "dv", label: "Dígito verificador (opcional)", type: "text", placeholder: "Ej. 62", optional: true },
            { name: "nombreCliente", label: "Nombre del cliente", type: "text", placeholder: "Distribuidora Istmeña S.A." },
            { name: "fechaEmision", label: "Fecha de emisión", type: "text", placeholder: "2026-02-01" },
            { name: "fechaVencimiento", label: "Fecha de vencimiento", type: "text", placeholder: "2026-03-01" },
            { name: "subtotal", label: "Subtotal", type: "number", step: "0.01", placeholder: "100.00" },
            { name: "itbms", label: "ITBMS", type: "number", step: "0.01", placeholder: "7.00" },
            { name: "total", label: "Total", type: "number", step: "0.01", placeholder: "107.00" },
            { name: "moneda", label: "Moneda", type: "text", placeholder: "USD" },
            { name: "cufe", label: "Código CUFE (opcional)", type: "text", placeholder: "FE01...", optional: true, maxLength: 66 }
        ]
    };

    const VALID_SAMPLE_CUFE = "FE0120000015567891700123000020260601000000000100111234567890123456";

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
        factura_dgi_valida: {
            documentType: "factura_comercial",
            document: {
                numeroFactura: "FAC-2048",
                rucEmisor: "8-888-8888",
                dv: "62",
                nombreCliente: "Hotel Pacífico S.A.",
                fechaEmision: "2026-06-01",
                fechaVencimiento: "2026-07-01",
                subtotal: 100.00,
                itbms: 10.00,
                total: 110.00,
                moneda: "USD",
                cufe: VALID_SAMPLE_CUFE,
                qrUrl: `https://dgi-fep.mef.gob.pa/Consultas/FacturasPorCUFE?chFE=${VALID_SAMPLE_CUFE}&iAmb=1`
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

    VeriDoc.config = {
        LIMITS,
        ALLOWED_MIME_TYPES,
        ALLOWED_EXTENSIONS,
        FIELD_LABELS,
        DOCUMENT_LABELS,
        DOCUMENT_SCHEMAS,
        PRESET_CASES
    };
})(window);
