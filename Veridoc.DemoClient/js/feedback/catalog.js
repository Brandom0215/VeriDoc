// Catálogo de mensajes sencillos y discretos para el usuario final
(function (global) {
    "use strict";

    const VeriDoc = (global.VeriDoc = global.VeriDoc || {});

    // Mensajes para errores de conexión, acceso, archivos y servidor
    const ERROR_ENTRIES = {
        OFFLINE: {
            tone: "invalid",
            badge: "Sin conexión",
            title: "No tienes conexión de red",
            message: "Tu navegador no detecta una conexión activa en este momento.",
            hint: "Revisa tu conexión a internet o red local y vuelve a intentar.",
            action: "retry"
        },
        NETWORK_UNREACHABLE: {
            tone: "invalid",
            badge: "Sin conexión",
            title: "No pudimos comunicarnos con el servidor",
            message: "El servicio de validación no está respondiendo en este momento.",
            hint: "Verifica que el servicio esté encendido e intenta nuevamente.",
            action: "retry"
        },
        REQUEST_TIMEOUT: {
            tone: "warn",
            badge: "Tiempo agotado",
            title: "La validación tardó demasiado",
            message: "El servidor no respondió dentro del tiempo esperado.",
            hint: "Espera unos segundos y vuelve a intentarlo.",
            action: "retry"
        },
        INVALID_API_URL: {
            tone: "warn",
            badge: "Configuración",
            title: "Dirección del servidor no válida",
            message: "La dirección configurada no tiene un formato correcto.",
            hint: "Abre Configuración y verifica la dirección del servidor.",
            action: "settings"
        },
        MISSING_API_KEY: {
            tone: "warn",
            badge: "Acceso requerido",
            title: "Falta la clave de acceso",
            message: "Necesitas ingresar tu clave para validar documentos.",
            hint: "Abre Configuración e ingresa tu clave de acceso.",
            action: "settings"
        },
        INVALID_API_KEY: {
            tone: "invalid",
            badge: "Acceso denegado",
            title: "Clave de acceso incorrecta",
            message: "La clave configurada no fue aceptada por el servidor.",
            hint: "Revisa tu clave en Configuración e intenta de nuevo.",
            action: "settings"
        },
        SERVICE_AUTH_NOT_CONFIGURED: {
            tone: "warn",
            badge: "No disponible",
            title: "Servicio temporalmente no disponible",
            message: "El acceso al servicio no está habilitado en este momento.",
            hint: "Intenta más tarde o comunícate con soporte.",
            action: "retry"
        },
        RATE_LIMIT_EXCEEDED: {
            tone: "warn",
            badge: "Espera un momento",
            title: "Demasiados intentos seguidos",
            message: "Se realizaron varias consultas en poco tiempo.",
            hint: "Espera unos segundos antes de volver a intentar.",
            action: "retry"
        },
        EMPTY_REQUEST_BODY: {
            tone: "warn",
            badge: "Datos faltantes",
            title: "Faltan datos por completar",
            message: "No se recibieron datos para revisar.",
            hint: "Completa los campos del formulario o adjunta un archivo."
        },
        INVALID_REQUEST_FORMAT: {
            tone: "warn",
            badge: "Datos inválidos",
            title: "No pudimos leer los datos enviados",
            message: "Algunos datos tienen un formato incorrecto.",
            hint: "Revisa lo escrito o vuelve al modo Formulario."
        },
        INVALID_JSON_FORMAT: {
            tone: "warn",
            badge: "Datos inválidos",
            title: "Formato de datos incorrecto",
            message: "El contenido escrito tiene errores de estructura.",
            hint: "Corrige el texto o cambia a la pestaña Formulario."
        },
        DOCUMENT_JSON_TOO_LARGE: {
            tone: "warn",
            badge: "Límite excedido",
            title: "Los datos ingresados son demasiado extensos",
            message: "El texto enviado supera el tamaño permitido.",
            hint: "Reduce el contenido e intenta nuevamente."
        },
        MISSING_FILE: {
            tone: "warn",
            badge: "Archivo faltante",
            title: "No se recibió el archivo",
            message: "Adjunta al menos un archivo para continuar.",
            hint: "Selecciona un documento en formato PDF, JPG o PNG."
        },
        EMPTY_FILE: {
            tone: "warn",
            badge: "Archivo vacío",
            title: "El archivo está vacío",
            message: "El documento seleccionado no contiene información.",
            hint: "Verifica el archivo en tu equipo y sube una copia válida."
        },
        FILE_TOO_LARGE: {
            tone: "warn",
            badge: "Archivo muy grande",
            title: "El archivo supera los 10 MB",
            message: "Solo se permiten documentos de hasta 10 MB.",
            hint: "Comprime el PDF o usa una foto más liviana."
        },
        PAYLOAD_TOO_LARGE: {
            tone: "warn",
            badge: "Archivo muy grande",
            title: "El envío supera el tamaño permitido",
            message: "Los archivos seleccionados exceden el límite de 10 MB.",
            hint: "Reduce el peso de los archivos e intenta otra vez."
        },
        UNSUPPORTED_FILE_SIGNATURE: {
            tone: "invalid",
            badge: "Archivo no aceptado",
            title: "El archivo no es un PDF o imagen válida",
            message: "El contenido del archivo no coincide con un PDF, JPG o PNG real.",
            hint: "Sube el archivo original sin cambiar manualmente su extensión."
        },
        UNSUPPORTED_MEDIA_TYPE: {
            tone: "warn",
            badge: "Formato no aceptado",
            title: "Formato no compatible",
            message: "El archivo enviado no está dentro de los formatos admitidos.",
            hint: "Usa únicamente archivos PDF, JPG o PNG."
        },
        CORRUPT_FILE: {
            tone: "invalid",
            badge: "Archivo dañado",
            title: "No pudimos abrir el archivo",
            message: "El PDF o imagen está dañado o protegido con contraseña.",
            hint: "Sube una copia sin clave o toma una foto nueva."
        },
        IMAGE_DIMENSIONS_EXCEEDED: {
            tone: "warn",
            badge: "Imagen muy grande",
            title: "La foto tiene una resolución demasiado alta",
            message: "Las dimensiones de la imagen superan el límite seguro.",
            hint: "Reduce el tamaño de la foto e intenta de nuevo."
        },
        PDF_PAGE_LIMIT_EXCEEDED: {
            tone: "warn",
            badge: "PDF muy extenso",
            title: "El PDF supera las 20 páginas permitidas",
            message: "Por seguridad solo se aceptan documentos de hasta 20 páginas.",
            hint: "Sube únicamente las páginas de tu cédula o factura."
        },
        MALWARE_SCANNER_UNAVAILABLE: {
            tone: "warn",
            badge: "No disponible",
            title: "Revisión de seguridad pausada",
            message: "No pudimos completar la revisión del archivo en este momento.",
            hint: "Espera unos segundos y vuelve a intentarlo.",
            action: "retry"
        },
        DATABASE_UNAVAILABLE: {
            tone: "warn",
            badge: "No disponible",
            title: "Historial no disponible",
            message: "En este momento no es posible consultar los registros guardados.",
            hint: "Intenta nuevamente en unos minutos.",
            action: "retry"
        },
        INTERNAL_SERVER_ERROR: {
            tone: "invalid",
            badge: "No completado",
            title: "No pudimos completar la validación",
            message: "Ocurrió un inconveniente temporal al procesar tu solicitud.",
            hint: "Intenta nuevamente en unos segundos.",
            action: "retry"
        }
    };

    // Mensajes rápidos para carga de archivos y acciones cotidianas
    const QUICK_MESSAGES = {
        fileFormatInvalid: "Formato no compatible. Usa solo archivos PDF, JPG o PNG.",
        fileEmpty: "El archivo está vacío. Selecciona otra copia del documento.",
        fileTooLarge: "El archivo supera los 10 MB. Comprímelo o usa una foto más liviana.",
        fileFakeHeader: "Este archivo no parece ser un PDF, JPG o PNG válido. Sube el archivo original.",
        multipleFilesNotice: "Solo se cargó el primer archivo en esta ranura.",
        fileAttached: "Archivo adjuntado.",
        fileRemoved: "Archivo quitado.",
        autoExtracted: "Datos leídos automáticamente y cargados en el formulario.",
        emptySubmissionTitle: "Nada para verificar",
        emptySubmissionMessage: "No se ha adjuntado ningún archivo ni llenado datos para la verificación. Adjunta un documento o completa el formulario antes de continuar.",
        formCleared: "Formulario limpiado.",
        connectionRestored: "Conexión restablecida.",
        referenceCopied: "Referencia copiada."
    };

    VeriDoc.feedbackCatalog = {
        ERROR_ENTRIES,
        QUICK_MESSAGES
    };
})(window);
