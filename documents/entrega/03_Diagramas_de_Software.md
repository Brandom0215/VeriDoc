# Diagramas de Software — VeriDoc API (v2.0)

| Campo | Detalle |
| :--- | :--- |
| **Proyecto** | VeriDoc API — Plataforma RESTful de Validación Documental y Forense en RAM |
| **Versión** | 2.0 (Entrega Final — Fases 1 a 4 Implementadas) |
| **Institución / Curso** | `[Nombre de la Universidad]` — `[Nombre de la Asignatura]` |
| **Equipo** | Brandom Arcia, Luis `[Apellido]`, Anthony `[Apellido]` |
| **Fecha** | `[DD/MM/AAAA]` |

> **Fidelidad arquitectónica:** Todos los diagramas de este documento representan exclusivamente los módulos, clases, interfaces, middlewares y flujos implementados y verificados con **102 pruebas automatizadas en xUnit** en la solución `Veridoc.slnx`.

---

## 1. Diagrama de Casos de Uso del Sistema (v2.0)

```mermaid
flowchart LR
    Eval(["Analista / Evaluador Demo"])
    Client(["Sistema Cliente / ERP Externo"])
    Supabase[("PostgreSQL en Supabase")]
    Clam["ClamAV Opcional (TCP 3310)"]

    subgraph VeridocSystem ["Sistema VeriDoc v2.0"]
        UC1["CU-01: Verificar disponibilidad (GET /api/health)"]
        UC2["CU-02: Validar documento JSON (POST /api/validations)"]
        UC3["CU-03: Validar documento con archivo PDF/Imagen (POST /api/validations/with-file)"]
        UC4["CU-04: Ejecutar forense en RAM, malware y PDF activo"]
        UC5["CU-05: Decodificar QR/MRZ, extraer PDF nativo y cruzar datos"]
        UC6["CU-06: Consultar catálogo de reglas (GET /api/validations/document-types)"]
        UC7["CU-07: Consultar historial de auditoría (GET /api/validations/history)"]
        UC8["CU-08: Verificar duplicidad HMAC/SHA-256/pHash y persistir sin PII"]
    end

    Eval --> UC1
    Eval --> UC2
    Eval --> UC3
    Eval --> UC6
    Eval --> UC7

    Client --> UC1
    Client --> UC2
    Client --> UC3
    Client --> UC6
    Client --> UC7

    UC3 -.->|"incluye"| UC4
    UC3 -.->|"incluye"| UC5
    UC2 -.->|"incluye"| UC8
    UC3 -.->|"incluye"| UC8

    UC4 -.->|"si Provider=ClamAv"| Clam
    UC8 --> Supabase
    UC7 --> Supabase
```

---

## 2. Arquitectura C4 — Nivel 1 (Contexto del Sistema)

```mermaid
flowchart TD
    User["Analista o Evaluador - Ingresa datos o arrastra PDF/JPG/PNG (anverso y reverso)"]
    ClientApp["Veridoc.DemoClient (JS Modular) o Sistema Cliente B2B"]
    VeridocAPI["Veridoc.API (.NET 10) - Reglas PA, Forense en RAM, Malware, QR/MRZ y PDF Nativo"]
    CloudDB[("Supabase PostgreSQL 16 - 6 tablas: Catálogo, Auditoría, Forense y Huellas sin PII")]

    User -->|"Usa interfaz Drag & Drop o consulta historial"| ClientApp
    ClientApp -->|"JSON (<=64KB) o Multipart (<=10MB) + X-Api-Key"| VeridocAPI
    VeridocAPI -->|"EF Core 10 + Npgsql sobre SSL (Puerto 6543)"| CloudDB
```

---

## 3. Arquitectura C4 — Nivel 2 (Contenedores)

```mermaid
flowchart LR
    subgraph ClientZone ["Entorno Cliente (Navegador / Integrador)"]
        DemoClient["Veridoc.DemoClient (HTML5 + CSS3 + JS Modular: config, feedback, api, ui, app)"]
        Swagger["Swagger UI / OpenAPI v1"]
        ExternalApp["ERP / Fintech / App Externa"]
    end

    subgraph BackendZone ["Servidor de Aplicación (.NET 10 / Kestrel)"]
        ApiHost["Veridoc.API (HTTP :5197 / HTTPS :7077 - Procesamiento 100% en RAM)"]
    end

    subgraph PersistenceZone ["Nube de Datos (Supabase)"]
        Supavisor["Supavisor Transaction Pooler (TCP/SSL :6543)"]
        PgDb[("PostgreSQL 16 - Esquema public (6 tablas, sin binarios ni PII)")]
    end

    DemoClient -->|"REST JSON / FormData + CORS + X-Api-Key"| ApiHost
    Swagger -->|"REST JSON / Multipart + X-Api-Key"| ApiHost
    ExternalApp -->|"REST JSON / Multipart + X-Api-Key"| ApiHost
    ApiHost -->|"Npgsql (MaxAutoPrepare=0)"| Supavisor
    Supavisor --> PgDb
```

---

## 4. Arquitectura C4 — Nivel 3 (Componentes Internos de `Veridoc.API` v2.0)

```mermaid
flowchart TD
    subgraph Pipeline ["1. Tubería HTTP, Seguridad y Feedback"]
        GlobalEx["GlobalExceptionMiddleware (X-Correlation-Id, 500 y 503)"]
        SecHeaders["SecurityHeadersMiddleware (CSP, nosniff, DENY, no-store)"]
        RateLim["RateLimiter (60 req/min por IP - HTTP 429)"]
        ApiKeyMw["ApiKeyAuthMiddleware (X-Api-Key FixedTimeEquals - HTTP 401)"]
        FbMod["Feedback/ (ApiErrorFactory, FeedbackCodes, FeedbackMessages)"]
    end

    subgraph Controllers ["2. Controladores Delgados"]
        HealthCtrl["HealthController (GET /api/health)"]
        ValCtrl["ValidationsController (POST JSON, POST with-file, GET types, GET history)"]
    end

    subgraph Services ["3. Orquestación y Huellas"]
        ValSvc["ValidationService (IValidationService)"]
        FpSvc["FingerprintService (HMAC-SHA256 y SHA-256)"]
    end

    subgraph Forensics ["4. Capa Forense y Seguridad Binaria en RAM"]
        ForensicSvc["FileForensicsService (EXIF/XMP/PDF, pHash Hamming, RiskScore)"]
        MagicVal["MagicBytesValidator (PDF/JPG/PNG)"]
        MalScan["IMalwareScannerService (EicarDemo / ClamAV)"]
        PdfAct["PdfActiveContentInspector (Anti-JS/Launch/OpenAction)"]
    end

    subgraph Extraction ["5. Capa de Extracción y Cruce"]
        QrMrz["QrAndMrzExtractorService + QrPayloadParser + MrzTd1Parser"]
        Cross["CrossCheckService (Factura QR/CUFE y Cédula Levenshtein)"]
        PdfExt["LocalPdfTextExtractor (PdfPig) + Puertos OCR/DGI"]
    end

    subgraph Validators ["6. Motor de Reglas (Patrón Strategy)"]
        IVal["IDocumentValidator"]
        CedVal["CedulaIdentidadValidator + PanamanianCedulaNormalizer (7 reglas)"]
        FacVal["FacturaComercialValidator + PanamaRucDvValidator + PanamaCufeValidator (10 reglas)"]
        JsonHelp["JsonElementHelper (Anti-ReDoS <= 200 / 512 chars)"]
    end

    subgraph DataLayer ["7. Persistencia (EF Core 10 + Ley 81)"]
        DbCtx["VeridocDbContext (6 entidades)"]
        FpStore["EfDocumentFingerprintStore (IDocumentFingerprintStore)"]
        DbInit["DbInitializer (DDL idempotente + ALTER TABLE + seed)"]
    end

    GlobalEx --> SecHeaders --> RateLim --> ApiKeyMw
    ApiKeyMw --> HealthCtrl
    ApiKeyMw --> ValCtrl
    GlobalEx -.-> FbMod
    ValCtrl -.-> FbMod
    ValCtrl --> ValSvc
    ValSvc --> FpSvc
    ValSvc --> ForensicSvc
    ForensicSvc --> MagicVal
    ForensicSvc --> MalScan
    ForensicSvc --> PdfAct
    ForensicSvc --> FpStore
    ValSvc --> QrMrz
    ValSvc --> Cross
    ValSvc --> PdfExt
    ValSvc --> IVal
    IVal -.-> CedVal
    IVal -.-> FacVal
    CedVal --> JsonHelp
    FacVal --> JsonHelp
    ValSvc --> DbCtx
    ValSvc --> FpStore
    FpStore --> DbCtx
    DbInit --> DbCtx
```

---

## 5. Diagrama de Clases e Interfaces Principales (v2.0)

```mermaid
classDiagram
    class ValidationsController {
        -IValidationService _validationService
        +ValidateDocument(ValidationRequestDto? req) Task~ActionResult~
        +ValidateDocumentWithFile(ValidationWithFileRequestDto req) Task~IActionResult~
        +GetSupportedDocumentTypes() ActionResult
        +GetValidationHistory(int limit) Task~ActionResult~
    }

    class ValidationService {
        -Dictionary~string, IDocumentValidator~ _validatorsByType
        -IFingerprintService _fingerprintService
        -IDocumentFingerprintStore? _fingerprintStore
        -IFileForensicsService _fileForensicsService
        -IQrAndMrzExtractorService _qrAndMrzExtractorService
        -ICrossCheckService _crossCheckService
        -ILocalPdfTextExtractor _localPdfTextExtractor
        -IOcrExtractionProvider _ocrExtractionProvider
        -IDgiVerificationClient _dgiVerificationClient
        +ValidateDocumentAsync(...) Task~ValidationResponseDto~
        +ValidateDocumentWithFileAsync(...) Task~ValidationWithFileOutcome~
        +GetValidationHistoryAsync(...) Task~IReadOnlyList~
    }

    class IFileForensicsService {
        <<interface>>
        +AnalyzeFilesAsync(string docType, IFormFile primary, IFormFile? back) Task~FileForensicsAnalysisResult~
    }

    class IMalwareScannerService {
        <<interface>>
        +ScanAsync(byte[] bytes) Task~MalwareScanResult~
    }

    class IQrAndMrzExtractorService {
        <<interface>>
        +ExtractAsync(...) Task~DocumentExtractionResult~
    }

    class ICrossCheckService {
        <<interface>>
        +Evaluate(string docType, JsonElement? doc, DocumentExtractionResult ext) CrossCheckOutcome
    }

    class ILocalPdfTextExtractor {
        <<interface>>
        +ExtractInvoiceFields(ValidatedFileBuffer pdfBuffer) PdfTextExtractionResult
    }

    class IDocumentValidator {
        <<interface>>
        +string DocumentType
        +GetRulesMetadata() IReadOnlyList~RuleMetadataDto~
        +Validate(JsonElement doc) List~ValidationErrorDto~
    }

    ValidationsController --> ValidationService : delega
    ValidationService --> IDocumentValidator : ejecuta estrategia
    ValidationService --> IFileForensicsService : analiza archivo en RAM
    ValidationService --> IQrAndMrzExtractorService : decodifica QR/MRZ
    ValidationService --> ICrossCheckService : cruza datos
    ValidationService --> ILocalPdfTextExtractor : autocompleta PDF
    IFileForensicsService --> IMalwareScannerService : escanea antes de parsear
```

---

## 6. Diagrama de Secuencia — Flujo `POST /api/validations/with-file` (v2.0)

```mermaid
sequenceDiagram
    actor Usuario as Analista / DemoClient
    participant Pipe as Middlewares (Ex + Sec + Rate + ApiKey)
    participant Ctrl as ValidationsController
    participant Svc as ValidationService
    participant For as FileForensicsService
    participant Ext as Extraction (PdfPig + ZXing + MRZ + CrossCheck)
    participant Val as IDocumentValidator
    participant DB as Supabase PostgreSQL

    Usuario->>Pipe: POST /api/validations/with-file (FormData <= 10 MB + X-Api-Key)
    Pipe->>Ctrl: Validado (401/429 si falla)
    Ctrl->>Svc: ValidateDocumentWithFileAsync(type, json, file, backFile)
    Svc->>For: AnalyzeFilesAsync(...) en MemoryStream
    For->>For: Magic Bytes -> Malware Scanner -> SHA-256 -> PdfActiveContent / ImageSharp pHash + EXIF
    alt Firma inválida, > 10 MB o archivo corrupto
        For-->>Ctrl: Rejection (HTTP 400 / 413 / 415 con Feedback amigable)
        Ctrl-->>Usuario: ApiErrorResponseDto (category + actionHint)
    else Archivo procesado en RAM
        For-->>Svc: FileForensicsAnalysisResult (Warnings, Errors, RiskScore, SafeBuffers)
        opt Sin datos manuales y PDF digital de factura
            Svc->>Ext: LocalPdfTextExtractor.ExtractInvoiceFields(buffer)
            Ext-->>Svc: extractedDocument (autocompletado)
        end
        Svc->>Val: Validate(parsedDocument) + Check HMAC Duplicate
        Val-->>Svc: ruleErrors
        opt Sin bloqueo de seguridad
            Svc->>Ext: QrAndMrzExtractorService + CrossCheckService
            Ext-->>Svc: qrDecoded, mrzDecoded, crossCheckMatched, mismatchErrors
        end
        Svc->>DB: INSERT validaciones + detalles_error + reportes_forenses + huellas_documentales
        DB-->>Svc: OK (cero binarios ni PII)
        Svc-->>Usuario: HTTP 200 OK (isValid, riskLevel, riskScore, forensics, extractedDocument, errors, warnings)
    end
```

---

## 7. Diagrama de Flujo Dual (JSON + Carga Forense de Archivos)

```mermaid
flowchart TD
    Start(["Inicio: Solicitud HTTP"]) --> Pipe["Middlewares: CorrelationId + SecurityHeaders + RateLimiter (60/min) + ApiKey"]
    Pipe -->|"Fallo seguridad"| ErrSec(["HTTP 401 / 429 con ApiErrorResponseDto"])
    Pipe -->|"OK"| Mode{"¿Endpoint?"}

    Mode -->|"POST /api/validations (JSON <= 64 KB)"| CheckJson{"¿JSON válido y MaxDepth <= 16?"}
    CheckJson -->|"No"| R400(["HTTP 400"])
    CheckJson -->|"Sí"| Rules["Ejecutar IDocumentValidator + Duplicidad HMAC"]

    Mode -->|"POST /api/validations/with-file (<= 10 MB)"| Magic{"¿Magic Bytes PDF/JPG/PNG válidos?"}
    Magic -->|"No"| R415(["HTTP 400 / 413 / 415"])
    Magic -->|"Sí"| Mal{"¿Malware o PDF con /JavaScript /Launch?"}
    Mal -->|"Sí"| Block["Bloqueo Seguridad (RiskScore=100, aborta extracción)"]
    Mal -->|"No"| Foren["Forense en RAM: SHA-256 + EXIF/PDF + pHash Hamming <= 5"]
    Foren --> AutoPdf{"¿Sin JSON manual y PDF nativo?"}
    AutoPdf -->|"Sí"| PdfExt["LocalPdfTextExtractor extrae campos en RAM"]
    AutoPdf -->|"No"| RulesFile
    PdfExt --> RulesFile["Reglas de negocio + Duplicidad HMAC"]
    RulesFile --> QrCross["Decodificación QR/MRZ TD1 + CrossCheckService"]

    Block --> Persist
    Rules --> Persist
    QrCross --> Persist["Descartar MemoryStream + Persistir auditoría en 6 tablas sin PII"]
    Persist --> R200(["HTTP 200 OK: veredicto, riesgo, forense, errores y warnings"])
```
