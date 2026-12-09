# Veridoc API — Matriz de Casos de Prueba y Resultados (v1.0 + Plan QA v2.0)

**Proyecto de pruebas:** `Veridoc.Tests` (xUnit v2.9.3 sobre .NET 10.0)\
**Comando de verificación:** `dotnet test Veridoc.slnx`\
**Estado v2.0 Completo (Fases 1–4 + Sistema de Feedback Ejecutado):** **102 ejecuciones xUnit (Casos `#01` a `#64` + 11 ejecuciones de `FeedbackSystemTests.cs` + pruebas de seguridad y borde) | 102 exitosas (100 % de acierto) | Duración Release: `558 ms`.**  
**Checklist manual de interfaz:** Caso `#65` (verificación visual end-to-end en `Veridoc.DemoClient`).

---

## 1. Pruebas v1.0 — Cédula de Identidad (`CedulaIdentidadValidatorTests.cs`)

| # | Método / Caso de Prueba | Categoría | Datos Ficticios de Entrada (Resumen) | Resultado Esperado | Resultado Obtenido | Estado |
| :-: | :--- | :--- | :--- | :--- | :--- | :-: |
| 01 | `Validate_ValidPanamanianCedulaFormats` (Caso 1) | Documento válido | `numeroCedula: "8-888-8888"`, fechas vigentes, titular de 31 años | `Errors` vacío (`IsValid = true`) | `Errors` vacío (`0` errores) | PASS |
| 02 | `Validate_ValidPanamanianCedulaFormats` (Caso 2) | Documento válido | `numeroCedula: "PE-12-345"`, Panameño nacido en el extranjero | `Errors` vacío (`IsValid = true`) | `Errors` vacío (`0` errores) | PASS |
| 03 | `Validate_ValidPanamanianCedulaFormats` (Caso 3) | Documento válido | `numeroCedula: "E-8-123456"`, Extranjero residente | `Errors` vacío (`IsValid = true`) | `Errors` vacío (`0` errores) | PASS |
| 04 | `Validate_ValidPanamanianCedulaFormats` (Caso 4) | Documento válido | `numeroCedula: "1-AV-12-345"`, Antes de la vigencia | `Errors` vacío (`IsValid = true`) | `Errors` vacío (`0` errores) | PASS |
| 05 | `Validate_MissingRequiredField` (`numeroCedula`) | Campo obligatorio ausente | JSON de cédula sin la propiedad `numeroCedula` | Error `REQUIRED_FIELD` en `numeroCedula` | Error `REQUIRED_FIELD` en `numeroCedula` | PASS |
| 06 | `Validate_MissingRequiredField` (`nombreCompleto`) | Campo obligatorio ausente | JSON de cédula sin la propiedad `nombreCompleto` | Error `REQUIRED_FIELD` en `nombreCompleto` | Error `REQUIRED_FIELD` en `nombreCompleto` | PASS |
| 07 | `Validate_MissingRequiredField` (`fechaNacimiento`) | Campo obligatorio ausente | JSON de cédula sin la propiedad `fechaNacimiento` | Error `REQUIRED_FIELD` en `fechaNacimiento` | Error `REQUIRED_FIELD` en `fechaNacimiento` | PASS |
| 08 | `Validate_InvalidCedulaFormat` | Formato incorrecto | `numeroCedula: "15-888-8888"` (provincia 15 inexistente) | Error `INVALID_CEDULA_FORMAT` en `numeroCedula` | Error `INVALID_CEDULA_FORMAT` en `numeroCedula` | PASS |
| 09 | `Validate_UnexpectedJsonTypeInStringField` | Tipo JSON inesperado | `numeroCedula: 8888888` (número entero en lugar de string) | Error controlado `INVALID_FORMAT` en `numeroCedula` | Error `INVALID_FORMAT` en `numeroCedula` | PASS |
| 10 | `Validate_InvalidBirthDateFormat` | Formato incorrecto | `fechaNacimiento: "15/05/1995"` (formato no ISO) | Error `INVALID_BIRTH_DATE` en `fechaNacimiento` | Error `INVALID_BIRTH_DATE` en `fechaNacimiento` | PASS |
| 11 | `Validate_FutureBirthDate` | Valor fuera de límites | `fechaNacimiento: "2028-01-01"` (fecha futura) | Error `INVALID_BIRTH_DATE` en `fechaNacimiento` | Error `INVALID_BIRTH_DATE` en `fechaNacimiento` | PASS |
| 12 | `Validate_AgeExceedingMaximumLimit` | Valor fuera de límites | `fechaNacimiento: "1880-01-01"` (edad $> 120$ años) | Error `INVALID_BIRTH_DATE` en `fechaNacimiento` | Error `INVALID_BIRTH_DATE` en `fechaNacimiento` | PASS |
| 13 | `Validate_UnderageHolder` | Valor fuera de límites | `fechaNacimiento: "2012-09-10"` (edad $13 < 18$ años) | Error `UNDERAGE_HOLDER` en `fechaNacimiento` | Error `UNDERAGE_HOLDER` en `fechaNacimiento` | PASS |
| 14 | `Validate_ExpiredAndInconsistentIssueExpiryDates` | Inconsistencia y vigencia | `fechaExpedicion: "2024-05-01"`, `fechaExpiracion: "2023-05-01"` | Errores `INCONSISTENT_ISSUE_EXPIRY_DATES` y `DOCUMENT_EXPIRED` | Ambos errores reportados en `fechaExpiracion` | PASS |

---

## 2. Pruebas v1.0 — Factura Comercial (`FacturaComercialValidatorTests.cs`)

| # | Método / Caso de Prueba | Categoría | Datos Ficticios de Entrada (Resumen) | Resultado Esperado | Resultado Obtenido | Estado |
| :-: | :--- | :--- | :--- | :--- | :--- | :-: |
| 15 | `Validate_ValidInvoiceWithSevenPercentItbms` | Documento válido | `FAC-0001`, `subtotal: 200`, `itbms: 14`, `total: 214`, `USD` | `Errors` vacío (`IsValid = true`) | `Errors` vacío (`0` errores) | PASS |
| 16 | `Validate_ValidTaxExemptInvoiceInPab` | Documento válido | `FAC-202605`, `subtotal: 150`, `itbms: 0`, `total: 150`, `PAB` | `Errors` vacío (`IsValid = true`) | `Errors` vacío (`0` errores) | PASS |
| 17 | `Validate_MissingNumeroFactura` | Campo obligatorio ausente | `numeroFactura: "   "` (solo espacios en blanco) | Error `REQUIRED_FIELD` en `numeroFactura` | Error `REQUIRED_FIELD` en `numeroFactura` | PASS |
| 18 | `Validate_MissingNumericSubtotal` | Campo obligatorio ausente | JSON de factura sin la propiedad numérica `subtotal` | Error `REQUIRED_FIELD` en `subtotal` | Error `REQUIRED_FIELD` en `subtotal` | PASS |
| 19 | `Validate_InvalidFieldFormats` (`numeroFactura`) | Formato incorrecto | `numeroFactura: "0001"` (sin prefijo `FAC-`) | Error `INVALID_FORMAT` en `numeroFactura` | Error `INVALID_FORMAT` en `numeroFactura` | PASS |
| 20 | `Validate_InvalidFieldFormats` (`rucEmisor`) | Formato incorrecto | `rucEmisor: "RUC_SIN_GUIONES"` | Error `INVALID_FORMAT` en `rucEmisor` | Error `INVALID_FORMAT` en `rucEmisor` | PASS |
| 21 | `Validate_InvalidFieldFormats` (`moneda`) | Formato incorrecto | `moneda: "EUR"` (moneda distinta de `USD`/`PAB`) | Error `INVALID_FORMAT` en `moneda` | Error `INVALID_FORMAT` en `moneda` | PASS |
| 22 | `Validate_StringInsteadOfDecimalInSubtotal` | Tipo JSON inesperado | `subtotal: "cien"` (string en campo numérico) | Error controlado `INVALID_FORMAT` en `subtotal` | Error `INVALID_FORMAT` en `subtotal` | PASS |
| 23 | `Validate_OutOfRangeAmounts` (`subtotal <= 0`) | Valor fuera de límites | `subtotal: 0.00`, `itbms: 0.00`, `total: 10.00` | Error `OUT_OF_RANGE_AMOUNT` en `subtotal` | Error `OUT_OF_RANGE_AMOUNT` en `subtotal` | PASS |
| 24 | `Validate_OutOfRangeAmounts` (`itbms < 0`) | Valor fuera de límites | `subtotal: 100.00`, `itbms: -5.00`, `total: 95.00` | Error `OUT_OF_RANGE_AMOUNT` en `itbms` | Error `OUT_OF_RANGE_AMOUNT` en `itbms` | PASS |
| 25 | `Validate_InconsistentTotal` | Inconsistencia aritmética | `subtotal: 100.00`, `itbms: 7.00`, `total: 120.00` | Error `INCONSISTENT_TOTAL` en `total` | Error `INCONSISTENT_TOTAL` en `total` | PASS |
| 26 | `Validate_InconsistentTaxRate` | Inconsistencia tributaria | `subtotal: 100.00`, `itbms: 12.00`, `total: 112.00` (tasa inválida en Panamá fuera de `0/7/10/15%`) | Error `INCONSISTENT_TAX_RATE` en `itbms` | Error `INCONSISTENT_TAX_RATE` en `itbms` | PASS |
| 27 | `Validate_InconsistentInvoiceDates` (Vencimiento) | Inconsistencia de fechas | `fechaEmision: "2026-06-10"`, `fechaVencimiento: "2026-06-01"` | Error `INCONSISTENT_INVOICE_DATES` en `fechaVencimiento` | Error `INCONSISTENT_INVOICE_DATES` en `fechaVencimiento` | PASS |
| 28 | `Validate_InconsistentInvoiceDates` (Emisión futura) | Valor fuera de límites | `fechaEmision: "2026-12-01"` (posterior a fecha de referencia) | Error `INCONSISTENT_INVOICE_DATES` en `fechaEmision` | Error `INCONSISTENT_INVOICE_DATES` en `fechaEmision` | PASS |

---

## 3. Pruebas v1.0 — Pipeline, Seguridad y Base de Datos (`ValidationPipelineAndEdgeCasesTests.cs`)

| # | Método / Caso de Prueba | Categoría | Escenario / Entrada | Resultado Esperado | Resultado Obtenido | Estado |
| :-: | :--- | :--- | :--- | :--- | :--- | :-: |
| 29 | `ValidateDocumentAsync_UnsupportedDocumentType` | Tipo no soportado | `documentType: "pasaporte"` | `IsValid = false`, `UNSUPPORTED_DOCUMENT_TYPE` | `IsValid = false`, `UNSUPPORTED_DOCUMENT_TYPE` | PASS |
| 30 | `ValidateDocumentAsync_NullDocumentNode` | Estructura incompleta | `documentType: "cedula_identidad"`, `document: null` | `IsValid = false`, `REQUIRED_FIELD` en `document` | `IsValid = false`, `REQUIRED_FIELD` en `document` | PASS |
| 31 | `GetSupportedDocumentTypes` | Catálogo de reglas | Consulta de metadatos de tipos documentales | 2 tipos con $\ge 5$ reglas cada uno | 2 tipos con 6 reglas cada uno | PASS |
| 32 | `ValidationsController_NullRequestBody` | Solicitud inválida | Cuerpo nulo enviado a `POST /api/validations` | `HTTP 400` (`EMPTY_REQUEST_BODY`) con `CorrelationId` | `HTTP 400` con `ApiErrorResponseDto` | PASS |
| 33 | `ApiKeyAuthMiddleware_MissingApiKeyHeader` | Seguridad (`X-Api-Key`) | Petición a `/api/validations` sin cabecera `X-Api-Key` | `HTTP 401` (`MISSING_API_KEY`) | `HTTP 401` | PASS |
| 34 | `ApiKeyAuthMiddleware_ValidatesProvidedKey` (Inválida) | Seguridad (`X-Api-Key`) | Petición con `X-Api-Key: "wrong-key"` | `HTTP 401` (`INVALID_API_KEY`) | `HTTP 401` | PASS |
| 35 | `ApiKeyAuthMiddleware_ValidatesProvidedKey` (Válida) | Seguridad (`X-Api-Key`) | Petición con `X-Api-Key: "secret-test-key"` | `HTTP 200 OK` | `HTTP 200 OK` | PASS |
| 36 | `GlobalExceptionMiddleware_DatabaseConnectionFailure` | Fallo PostgreSQL | Fallo de contexto con `RequirePersistence = true` | `HTTP 500` (`INTERNAL_SERVER_ERROR`) sin filtrar secretos | `HTTP 500` controlado | PASS |
| 37 | `HealthController_GetHealth_Returns200Ok` | Disponibilidad | `GET /api/health` | `HTTP 200 OK` (`status = "Healthy"`) | `HTTP 200 OK` | PASS |
| 38 | `PostgresConnectionStringHelper_ValidSupabaseUri` | Integración Supabase | URL `postgresql://...pooler.supabase.com:6543/postgres` | Cadena Npgsql con `SSL Mode=Require` y `MaxAutoPrepare=0` | Normalizada correctamente | PASS |
| 39 | `GlobalExceptionMiddleware_MaliciousCorrelationId` | Anti-Log Injection | `X-Correlation-Id` con `\r\n` y `<script>` | Se reemplaza por GUID limpio de 32 caracteres | Cabecera sanitizada | PASS |
| 40 | `ValidateDocumentAsync_OversizedDocumentType` | Anti-Overflow SQL | `documentType` de 150 caracteres (`> 64`) | `IsValid = false`, `INVALID_FORMAT` y truncado a 64 | Rechazado y truncado | PASS |
| 41 | `CedulaValidator_OversizedStringField` | Anti-ReDoS | `nombreCompleto` de 300 caracteres (`> 200`) | Error `INVALID_FORMAT` sin evaluar regex pesada | Error `INVALID_FORMAT` | PASS |

---

## 4. Plan de Pruebas v2.0 — Nuevas Integraciones y Carga de Archivos

> Estos casos se automatizarán en `Veridoc.Tests` conforme avance cada fase del plan definido en [Veridoc_ADR_y_Planificacion.md](Veridoc_ADR_y_Planificacion.md).

### 4.1. Fase 1 — Normalización, Reglas Fiscales PA (DGI/SFEP) y Duplicidad HMAC

| # | Caso de Prueba Planificado | Fase | Escenario / Entrada Ficticia | Resultado Esperado | Estado |
| :-: | :--- | :-: | :--- | :--- | :-: |
| 42 | `CedulaNormalizer_StripsLeadingZeros` | Fase 1 | `"08-0800-00123"` y `"01-AV-0012-00345"` | Se normalizan a `"8-800-123"` y `"1-AV-12-345"` antes de validar/hashear | PASS |
| 43 | `Cedula_DuplicateDetectedDespiteLeadingZeros` | Fase 1 | Primera validación con `"8-800-123"`, segunda con `"08-0800-00123"` | Mismo `IDENTITY_HMAC`; segunda ejecución reporta `DUPLICATE_DOCUMENT_DETECTED` | PASS |
| 44 | `Factura_ValidItbmsTenAndFifteenPercent` | Fase 1 | `subtotal: 100`, `itbms: 10`, `total: 110` y `subtotal: 100`, `itbms: 15`, `total: 115` | `IsValid = true` (tasas fiscales panameñas 10 % y 15 % aceptadas) | PASS |
| 45 | `Factura_InvalidItbmsNonStandardRate` | Fase 1 | `subtotal: 100`, `itbms: 12`, `total: 112` (12 % inexistente en Panamá) | Error `INCONSISTENT_TAX_RATE` en `itbms` | PASS |
| 46 | `PanamaRucDvValidator_ValidNaturalAndJuridicalRuc` | Fase 1 | RUCs ficticios con DV matemáticamente correcto (módulo 11 DGI) | `IsValid = true` | PASS |
| 47 | `PanamaRucDvValidator_InvalidCheckDigit` | Fase 1 | RUC con estructura válida pero `dv` alterado | Error `INVALID_RUC_DV` en `rucEmisor` / `dv` | PASS |
| 48 | `Factura_ValidCufeAndOfficialDgiQrUrl` | Fase 1 | `cufe` válido de 66 caracteres (`FE...`) + URL `https://dgi-fep.mef.gob.pa/...` | `IsValid = true` | PASS |
| 49 | `Factura_SuspiciousNonOfficialQrDomain` | Fase 1 | `qrUrl: "https://factura-falsa.example.com/?chFE=..."` | Error `INVALID_DGI_QR_DOMAIN` en `qrUrl` | PASS |
| 50 | `Factura_DuplicateCompositeKeyBlocked` | Fase 1 | Misma combinación `RUC + NumeroFactura + FechaEmision + Total` enviada dos veces | Mismo `INVOICE_COMPOSITE_HMAC`; segunda solicitud reporta `DUPLICATE_INVOICE_COMPOSITE` | PASS |
| 51 | `Persistence_DuplicateHashesNeverStorePii` | Fase 1 | Inspección de filas creadas en `huellas_documentales` | Solo existe hash hex de 64 chars; ningún número de cédula, RUC ni monto en claro | PASS |

### 4.2. Fase 2 — Capa Forense de Archivos (SHA-256, EXIF/XMP/PDF, pHash) y Seguridad Multipart

| # | Caso de Prueba Planificado | Fase | Escenario / Entrada Ficticia | Resultado Esperado | Estado |
| :-: | :--- | :-: | :--- | :--- | :-: |
| 52 | `FileUpload_RejectsFakePdfWithInvalidMagicBytes` | Fase 2 | Archivo `.pdf` cuyos primeros bytes son texto plano o `MZ` (ejecutable) | `HTTP 415` / `400` (`UNSUPPORTED_FILE_SIGNATURE`) sin invocar parser PDF | PASS |
| 53 | `FileUpload_RejectsOversizedFileOver10Mb` | Fase 2 | Solicitud `multipart/form-data` con archivo de `11 MB` | `HTTP 413 Payload Too Large` controlado | PASS |
| 54 | `FileForensics_DuplicateExactSha256Blocked` | Fase 2 | Subir exactamente el mismo PDF/PNG dos veces a `/api/validations/with-file` | Segunda carga detecta `FILE_SHA256` existente y reporta `DUPLICATE_EXACT_FILE` | PASS |
| 55 | `FileForensics_DetectsPhotoshopInExifMetadata` | Fase 2 | Imagen JPEG ficticia con tag EXIF `Software: Adobe Photoshop` en una cédula | `Warnings` contiene `FORENSIC_EDITING_SOFTWARE_DETECTED`, `riskLevel = "High"` | PASS |
| 56 | `FileForensics_DetectsILovePdfAsMediumWarning` | Fase 2 | PDF ficticio válido con `Producer: iLovePDF` | `isValid = true` (sin falso positivo duro), `Warnings` con alerta y `riskLevel = "Medium"` | PASS |
| 57 | `FileForensics_DetectsVisualDuplicateViaPHash` | Fase 2 | Misma imagen recomprimida/renombrada (distinto SHA-256, distancia Hamming $\le 5$) | Reporta `DUPLICATE_VISUAL_DOCUMENT` sin depender del nombre de archivo | PASS |
| 58 | `FileForensics_CleanOriginalPdfLowRisk` | Fase 2 | PDF fiscal limpio generado sin software de edición ni duplicados previos | `isValid = true`, `riskLevel = "Low"`, `riskScore = 0`, archivo no persiste en disco | PASS |

### 4.3. Fase 3 y Fase 4 — Decodificación QR/MRZ, Cruce Anti-Alteración y Extracción PDF

| # | Caso de Prueba Planificado | Fase | Escenario / Entrada Ficticia | Resultado Esperado | Estado |
| :-: | :--- | :-: | :--- | :--- | :-: |
| 59 | `QrExtractor_ValidDgiSfepQrMatchesInvoice` | Fase 3 | Imagen/PDF con QR oficial SFEP cuyo `chFE` coincide con los campos de la factura | `forensics.qrDecoded = true`, `crossCheckMatched = true`, `isValid = true` | PASS |
| 60 | `QrExtractor_AlteredInvoiceFailsCrossCheck` | Fase 3 | Total o RUC declarado difiere de los datos embebidos en el QR/CUFE del PDF | Error `QR_DATA_MISMATCH` (`isValid = false`, `riskLevel = "High"`) | PASS |
| 61 | `MrzParser_ValidTd1IcaoChecksumsMatchCedula` | Fase 3 | 3 líneas MRZ TD1 válidas con dígitos de control correctos coincidiendo con frente | `forensics.mrzDecoded = true`, `crossCheckMatched = true`, `isValid = true` | PASS |
| 62 | `MrzParser_AlteredFrontNameMismatchWithBack` | Fase 3 | Nombre o cédula del frente no coincide con el QR/MRZ del reverso | Error `IDENTITY_CROSSCHECK_MISMATCH` (`isValid = false`, `riskLevel = "High"`) | PASS |
| 63 | `MrzParser_InvalidIcaoCheckDigitDetected` | Fase 3 | Línea MRZ con fecha o número alterado cuyo dígito verificador ICAO no cuadra | Error `INVALID_MRZ_CHECKSUM` | PASS |
| 64 | `LocalPdfTextExtractor_ExtractsFieldsFromNativePdf` | Fase 4 | Factura electrónica PDF nativa con texto seleccionable (sin JSON manual) | Extrae `numeroFactura`, `rucEmisor`, `cufe`, `subtotal`, `itbms`, `total` y valida | PASS |
| 65 | `DemoClient_UploadFlowEndToEndManualChecklist` | Fase 2–4 | Carga Drag & Drop (PDF factura y Anverso/Reverso cédula) en `Veridoc.DemoClient` | Muestra vista previa, autocompletado PDF, `RiskScore`, `SHA-256`, alertas forenses y tabla de errores | MANUAL |

---

### 4.4. Sistema Centralizado de Retroalimentación (`FeedbackSystemTests.cs` — 11 ejecuciones xUnit)

| # | Método / Caso de Prueba | Categoría | Escenario / Entrada | Resultado Esperado | Estado |
| :-: | :--- | :--- | :--- | :--- | :-: |
| 66 | `ApiErrorFactory_Create_ReturnsCategoryAndActionHintFromCatalog` | Feedback Backend | Creación de `ApiErrorResponseDto` para `FILE_TOO_LARGE` | Incluye `category = "file"`, mensaje amigable y `actionHint` | PASS |
| 67 | `FeedbackMessages_UnknownCode_ReturnsSafeFallbackEntry` | Feedback Backend | Código no catalogado (`UNEXPECTED_CODE_XYZ`) | Respaldo seguro `category = "system"` sin texto técnico | PASS |
| 68 | `FeedbackMessages_FileMessages_UseFriendlySlotLabels` (2 casos) | Feedback Backend | Campos `file` y `backFile` en mensajes de error | Usa etiquetas amigables (`adjunto`, `del reverso`) sin nombres internos | PASS |
| 69 | `GlobalExceptionMiddleware_HistoryWithoutDatabase_Returns503` | Resiliencia BD | `GET /api/validations/history` sin `DbContext` | `HTTP 503` (`DATABASE_UNAVAILABLE`, `category = "connection"`) | PASS |
| 70 | `ApiKeyAuthMiddleware_MissingKey_ReturnsAuthCategoryAndActionHint` | Seguridad / Feedback | Petición sin `X-Api-Key` | `HTTP 401` (`MISSING_API_KEY`, `category = "auth"`, `actionHint`) | PASS |
| 71 | `ValidateDocumentWithFile_EmptyFile_Returns400WithFriendlyFeedback` | Multipart / Feedback | Archivo vacío (`0 bytes`) | `HTTP 400` (`EMPTY_FILE`, `category = "file"`) | PASS |
| 72 | `ValidateDocumentWithFile_SpoofedPdf_Returns415WithFriendlyFeedback` | Multipart / Seguridad | Texto plano renombrado a `.pdf` | `HTTP 415` (`UNSUPPORTED_FILE_SIGNATURE`, `category = "file"`) | PASS |
| 73 | `ValidateDocumentWithFile_CorruptPdf_Returns400WithFriendlyFeedback` | Multipart / Forense | Cabecera `%PDF-1.7` con cuerpo dañado | `HTTP 400` (`CORRUPT_FILE`, `category = "file"`) | PASS |
| 74 | `ValidateDocumentWithFile_OversizedFile_Returns413WithFriendlyFeedback` | Multipart / Límites | Archivo de `10 MB + 1 byte` | `HTTP 413` (`FILE_TOO_LARGE`, `category = "file"`) | PASS |
| 75 | `ValidateDocumentWithFile_MalformedDocumentJson_Returns400` | Multipart / Datos | `documentJson` truncado/inválido | `HTTP 400` (`INVALID_JSON_FORMAT`, `category = "data"`) | PASS |
