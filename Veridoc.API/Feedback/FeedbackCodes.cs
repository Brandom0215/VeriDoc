namespace Veridoc.API.Feedback;

/// <summary>Códigos centralizados para evitar textos repetidos en el backend.</summary>
public static class FeedbackCodes
{
#pragma warning disable CS1591
    // Acceso y autenticación
    public const string ServiceAuthNotConfigured = "SERVICE_AUTH_NOT_CONFIGURED";
    public const string MissingApiKey = "MISSING_API_KEY";
    public const string InvalidApiKey = "INVALID_API_KEY";
    public const string InsufficientPermissions = "INSUFFICIENT_PERMISSIONS";

    // Solicitud y límites
    public const string EmptyRequestBody = "EMPTY_REQUEST_BODY";
    public const string InvalidRequestFormat = "INVALID_REQUEST_FORMAT";
    public const string InvalidJsonFormat = "INVALID_JSON_FORMAT";
    public const string DocumentJsonTooLarge = "DOCUMENT_JSON_TOO_LARGE";
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
    public const string UnsupportedMediaType = "UNSUPPORTED_MEDIA_TYPE";
    public const string RateLimitExceeded = "RATE_LIMIT_EXCEEDED";

    // Archivos PDF e imágenes
    public const string MissingFile = "MISSING_FILE";
    public const string EmptyFile = "EMPTY_FILE";
    public const string FileTooLarge = "FILE_TOO_LARGE";
    public const string UnsupportedFileSignature = "UNSUPPORTED_FILE_SIGNATURE";
    public const string CorruptFile = "CORRUPT_FILE";
    public const string ImageDimensionsExceeded = "IMAGE_DIMENSIONS_EXCEEDED";
    public const string PdfPageLimitExceeded = "PDF_PAGE_LIMIT_EXCEEDED";

    // Seguridad y análisis forense
    public const string MalwareDetected = "MALWARE_DETECTED";
    public const string MalwareScanSkipped = "MALWARE_SCAN_SKIPPED";
    public const string MalwareScannerUnavailable = "MALWARE_SCANNER_UNAVAILABLE";
    public const string SuspiciousPdfActiveContent = "SUSPICIOUS_PDF_ACTIVE_CONTENT";
    public const string DuplicateExactFile = "DUPLICATE_EXACT_FILE";
    public const string DuplicateVisualDocument = "DUPLICATE_VISUAL_DOCUMENT";
    public const string ForensicEditingSoftwareDetected = "FORENSIC_EDITING_SOFTWARE_DETECTED";
    public const string ForensicPdfIncrementalUpdate = "FORENSIC_PDF_INCREMENTAL_UPDATE";
    public const string ForensicPdfDateMismatch = "FORENSIC_PDF_DATE_MISMATCH";
    public const string UnrelatedDocumentContent = "UNRELATED_DOCUMENT_CONTENT";

    // Reglas y extracción
    public const string RequiredField = "REQUIRED_FIELD";
    public const string InvalidFormat = "INVALID_FORMAT";
    public const string UnsupportedDocumentType = "UNSUPPORTED_DOCUMENT_TYPE";
    public const string DuplicateDocumentDetected = "DUPLICATE_DOCUMENT_DETECTED";
    public const string DuplicateInvoiceComposite = "DUPLICATE_INVOICE_COMPOSITE";
    public const string PdfNoSelectableText = "PDF_NO_SELECTABLE_TEXT";
    public const string IdentityPartialAutoExtract = "IDENTITY_PARTIAL_AUTOEXTRACT";
    public const string DgiCufeNotFound = "DGI_CUFE_NOT_FOUND";

    // Recursos y catálogo
    public const string ValidationNotFound = "VALIDATION_NOT_FOUND";
    public const string RuleNotFound = "RULE_NOT_FOUND";

    // Disponibilidad y sistema
    public const string DatabaseUnavailable = "DATABASE_UNAVAILABLE";
    public const string InternalServerError = "INTERNAL_SERVER_ERROR";
#pragma warning restore CS1591
}
