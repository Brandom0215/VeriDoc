namespace Veridoc.API.Feedback;

/// <summary>Entrada de retroalimentación con categoría, mensaje claro y sugerencia breve.</summary>
public sealed record FeedbackEntry(string Category, string Message, string? ActionHint = null);

/// <summary>Mensajes sencillos y discretos para el usuario final.</summary>
public static class FeedbackMessages
{
    private static readonly Dictionary<string, FeedbackEntry> Catalog = new(StringComparer.OrdinalIgnoreCase)
    {
        // Acceso y configuración
        [FeedbackCodes.ServiceAuthNotConfigured] = new(
            "auth",
            "El acceso al servicio no está disponible en este momento.",
            "Intenta nuevamente más tarde o avisa al administrador."),
        [FeedbackCodes.MissingApiKey] = new(
            "auth",
            "Falta la clave de acceso para continuar.",
            "Abre Configuración e ingresa tu clave de acceso."),
        [FeedbackCodes.InvalidApiKey] = new(
            "auth",
            "La clave de acceso no es válida.",
            "Verifica la clave en Configuración e intenta otra vez."),
        [FeedbackCodes.InsufficientPermissions] = new(
            "auth",
            "Tu clave de acceso no tiene permisos para realizar esta acción administrativa.",
            "Utiliza una clave con rol de administrador para modificar reglas o eliminar registros."),

        // Solicitud y datos enviados
        [FeedbackCodes.EmptyRequestBody] = new(
            "data",
            "No se recibieron datos para validar.",
            "Completa el formulario antes de enviar."),
        [FeedbackCodes.InvalidRequestFormat] = new(
            "data",
            "Los datos enviados tienen un formato incorrecto.",
            "Revisa la información ingresada e intenta de nuevo."),
        [FeedbackCodes.InvalidJsonFormat] = new(
            "data",
            "Los datos del documento no tienen un formato válido.",
            "Revisa los campos o vuelve al modo Formulario."),
        [FeedbackCodes.DocumentJsonTooLarge] = new(
            "data",
            "Los datos ingresados superan el tamaño permitido.",
            "Reduce el texto enviado e intenta nuevamente."),
        [FeedbackCodes.PayloadTooLarge] = new(
            "file",
            "El archivo supera el límite máximo de 10 MB.",
            "Comprime el documento o reduce la resolución de la foto."),
        [FeedbackCodes.UnsupportedMediaType] = new(
            "file",
            "El tipo de archivo o envío no es compatible.",
            "Usa únicamente archivos PDF, JPG o PNG."),
        [FeedbackCodes.RateLimitExceeded] = new(
            "connection",
            "Se realizaron demasiadas solicitudes seguidas.",
            "Espera unos segundos y vuelve a intentar."),

        // Archivos PDF e imágenes
        [FeedbackCodes.MissingFile] = new(
            "file",
            "Debes adjuntar al menos un archivo.",
            "Selecciona un archivo PDF, JPG o PNG."),
        [FeedbackCodes.EmptyFile] = new(
            "file",
            "El archivo adjunto está vacío.",
            "Verifica que el archivo se haya guardado bien y vuelve a subirlo."),
        [FeedbackCodes.FileTooLarge] = new(
            "file",
            "El archivo supera el límite máximo de 10 MB.",
            "Comprime el PDF o usa una foto más liviana."),
        [FeedbackCodes.UnsupportedFileSignature] = new(
            "file",
            "El archivo no corresponde a un PDF, JPG o PNG válido.",
            "Sube el archivo original sin cambiar su extensión."),
        [FeedbackCodes.CorruptFile] = new(
            "file",
            "El archivo está dañado o no se pudo leer.",
            "Intenta con otra copia del documento o una foto nueva."),
        [FeedbackCodes.ImageDimensionsExceeded] = new(
            "file",
            "La imagen tiene dimensiones demasiado grandes.",
            "Reduce el tamaño de la imagen y vuelve a intentarlo."),
        [FeedbackCodes.PdfPageLimitExceeded] = new(
            "file",
            "El archivo PDF supera el máximo de 20 páginas permitido.",
            "Sube únicamente las páginas correspondientes al documento."),

        // Recursos y catálogo
        [FeedbackCodes.ValidationNotFound] = new(
            "data",
            "No se encontró el registro de validación solicitado.",
            "Verifica el identificador en el historial e intenta nuevamente."),
        [FeedbackCodes.RuleNotFound] = new(
            "data",
            "No se encontró la regla indicada para ese tipo documental.",
            "Consulta el catálogo de tipos de documentos para verificar los códigos válidos."),

        // Seguridad y disponibilidad
        [FeedbackCodes.MalwareScannerUnavailable] = new(
            "connection",
            "La verificación de seguridad no está disponible temporalmente.",
            "Espera unos instantes y vuelve a intentarlo."),
        [FeedbackCodes.DatabaseUnavailable] = new(
            "connection",
            "El historial no está disponible en este momento.",
            "Intenta nuevamente más tarde."),
        [FeedbackCodes.InternalServerError] = new(
            "system",
            "No pudimos completar tu solicitud en este momento.",
            "Intenta nuevamente en unos segundos.")
    };

    /// <summary>Obtiene el mensaje del catálogo o un respaldo discreto.</summary>
    public static FeedbackEntry Get(string errorCode)
    {
        if (Catalog.TryGetValue(errorCode, out FeedbackEntry? entry))
        {
            return entry;
        }

        return new FeedbackEntry(
            "system",
            "No fue posible procesar la solicitud.",
            "Verifica los datos e intenta nuevamente.");
    }

    /// <summary>Convierte el campo interno de archivo a una etiqueta amigable.</summary>
    public static string GetFileLabel(string fieldName) =>
        string.Equals(fieldName, "backFile", StringComparison.OrdinalIgnoreCase)
            ? "del reverso"
            : "adjunto";

    /// <summary>Mensaje amigable cuando un archivo está vacío.</summary>
    public static string EmptyFileFor(string fieldName) =>
        $"El archivo {GetFileLabel(fieldName)} está vacío.";

    /// <summary>Mensaje amigable cuando un archivo excede 10 MB.</summary>
    public static string FileTooLargeFor(string fieldName) =>
        $"El archivo {GetFileLabel(fieldName)} supera el límite máximo de 10 MB.";

    /// <summary>Mensaje amigable cuando el contenido real del archivo no es PDF, JPG ni PNG.</summary>
    public static string UnsupportedSignatureFor(string fieldName) =>
        $"El archivo {GetFileLabel(fieldName)} no es un PDF, JPG o PNG válido.";
}
