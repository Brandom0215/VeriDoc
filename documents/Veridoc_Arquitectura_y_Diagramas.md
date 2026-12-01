# Veridoc API — Arquitectura, Diagramas C4, Flujo y Modelo Entidad-Relación (v2.0)

**Proyecto:** Veridoc API (MVP v1.0 + Arquitectura Objetivo v2.0)\
**Stack:** C# (.NET 10), ASP.NET Core Web API, Entity Framework Core, PostgreSQL (Supabase) y Cliente Web Ligero (HTML5 + CSS3 + JS/Fetch)

> **Nota de fidelidad arquitectónica:** Los diagramas de este documento distinguen claramente entre la **base operativa implementada en v1.0** y los **módulos v2.0 aprobados para construcción por fases** (marcados con `[v2.0]`: Capa Forense, Decodificación QR/MRZ, Huellas Documentales e Interfaz de Carga de Archivos).

---

## 1. Diagramas C4 del Sistema

### 1.1. Nivel 1: Diagrama C4 de Contexto

Muestra cómo **Veridoc API** interactúa con el usuario/evaluador, la interfaz web con carga de archivos y el almacenamiento en la nube (Supabase PostgreSQL).

```mermaid
flowchart TD
    User["Usuario o Evaluador - Ingresa datos JSON o sube PDF e imagenes (anverso y reverso)"]
    ClientSys["Sistema Cliente o Veridoc.DemoClient - Consola web con Drag and Drop de archivos"]
    VeridocSystem["Veridoc API - Motor RESTful de validacion, analisis forense y cruce QR/MRZ (.NET 10)"]
    SupabaseDB[("PostgreSQL en Supabase - Catalogo de reglas, historial y huellas HMAC/SHA256/pHash (sin PII ni archivos)")]

    User -->|"Llena formulario o adjunta PDF/JPG/PNG y revisa riesgo"| ClientSys
    ClientSys -->|"POST JSON (<=64KB) o multipart/form-data (<=10MB) + X-Api-Key"| VeridocSystem
    VeridocSystem -->|"Consultas y registros EF Core sobre SSL (solo metadatos y hashes)"| SupabaseDB
```

---

### 1.2. Nivel 2: Diagrama C4 de Contenedores

Muestra los contenedores tecnológicos desacoplados y la evolución de la interfaz `Veridoc.DemoClient` para soportar carga de archivos y visualización forense.

```mermaid
flowchart LR
    subgraph Cliente ["Entorno del Cliente Externo"]
        DemoUI["Veridoc.DemoClient (HTML5 + CSS3 + JS Fetch: Formulario, JSON y Carga PDF/Imagen)"]
        SwaggerUI["Swagger UI / Cliente HTTP (OpenAPI v1)"]
    end

    subgraph Backend ["Servidor de Aplicacion (.NET 10)"]
        WebApi["Veridoc.API (ASP.NET Core Web API - Procesamiento de archivos 100% en RAM)"]
    end

    subgraph CloudDB ["Almacenamiento Cloud (Supabase)"]
        Postgres[("PostgreSQL 16 - Esquema public (Sin archivos binarios ni PII)")]
    end

    DemoUI -->|"POST /api/validations (JSON) y POST /api/validations/with-file (multipart) + X-Api-Key"| WebApi
    SwaggerUI -->|"HTTP/JSON y Multipart + X-Api-Key"| WebApi
    WebApi -->|"TCP/SSL (Puerto 6543) Npgsql + EF Core 10"| Postgres
```

---

### 1.3. Nivel 3: Diagrama C4 de Componentes (Interior de `Veridoc.API`)

Muestra la arquitectura monolítica modular actual (v1.0) extendida con las nuevas capas `Forensics/` y `Extraction/` (v2.0).

```mermaid
flowchart TD
    subgraph Pipeline ["Tuberia HTTP y Seguridad (Middlewares)"]
        ExMw["GlobalExceptionMiddleware (X-Correlation-Id sanitizado y errores 500)"]
        SecMw["SecurityHeadersMiddleware (CSP, nosniff, DENY, no-store)"]
        RateMw["RateLimiter (60 req/min por IP - HTTP 429)"]
        AuthMw["ApiKeyAuthMiddleware (Validacion X-Api-Key en tiempo constante - HTTP 401)"]
    end

    subgraph Controllers ["Capa de Controladores (Delgados)"]
        HealthCtrl["HealthController (GET /api/health)"]
        ValCtrl["ValidationsController (POST JSON <=64KB, POST with-file <=10MB, GET catalog, GET history)"]
    end

    subgraph Services ["Orquestacion de Negocio"]
        ValSvc["ValidationService (Orquesta Forense + Extraccion + Reglas + Duplicidad + Auditoria)"]
    end

    subgraph Forensics ["Capa 1: Forense de Archivos en RAM (v2.0)"]
        ForensicSvc["FileForensicsService (Magic Bytes, SHA-256, EXIF/XMP/PDF Info, pHash Hamming)"]
    end

    subgraph Extraction ["Capa 2: Extraccion y Cruce QR / MRZ / PDF (v2.0)"]
        QrMrzSvc["QrAndMrzExtractorService (ZXing QR SFEP/Cedula, Parser MRZ TD1 ICAO 9303)"]
        OcrPort["IOcrExtractionProvider (LocalPdfTextExtractor PdfPig / Puerto OCR Cloud Fase 4)"]
    end

    subgraph Validators ["Capa 3: Reglas de Negocio (Patron Strategy)"]
        IVal["IDocumentValidator (Interfaz comun)"]
        CedVal["CedulaIdentidadValidator (Normalizacion, Formato PA, Edad, Fechas, Cruce QR/MRZ)"]
        FacVal["FacturaComercialValidator (RUC+DV DGI, ITBMS 0/7/10/15%, CUFE, Totales, Fechas)"]
        JsonHelper["JsonElementHelper (Lectura segura de tipos y longitudes)"]
    end

    subgraph DataLayer ["Capa de Acceso a Datos (EF Core + Ley 81)"]
        DbInit["DbInitializer (DDL idempotente y auto-seed de catalogo)"]
        DbCtx["VeridocDbContext (Entidades + Huellas HMAC/SHA256/pHash)"]
        ConnHelper["PostgresConnectionStringHelper (URI Supabase + Pooler 6543)"]
    end

    ExMw --> SecMw
    SecMw --> RateMw
    RateMw --> AuthMw
    AuthMw --> HealthCtrl
    AuthMw --> ValCtrl
    ValCtrl --> ValSvc
    ValSvc --> ForensicSvc
    ValSvc --> QrMrzSvc
    ValSvc --> OcrPort
    ValSvc --> IVal
    IVal -.->|"implementado por"| CedVal
    IVal -.->|"implementado por"| FacVal
    CedVal --> JsonHelper
    FacVal --> JsonHelper
    ValSvc --> DbCtx
    ForensicSvc --> DbCtx
    DbInit --> DbCtx
    ConnHelper --> DbCtx
```

---

## 2. Diagrama de Flujo Dual (JSON + Carga de Archivo Forense y QR/MRZ)

Representa el recorrido completo tanto para solicitudes JSON puras (`POST /api/validations`) como para solicitudes con archivo adjunto (`POST /api/validations/with-file`).

```mermaid
flowchart TD
    Start(["Inicio: Solicitud HTTP entrante"]) --> GenCorr["GlobalExceptionMiddleware: Sanitizar o generar X-Correlation-Id"]
    GenCorr --> CheckRate{"RateLimiter: ¿Supera 60 req/min por IP?"}
    CheckRate -->|"Si"| Ret429(["HTTP 429 Too Many Requests"])
    CheckRate -->|"No"| CheckAuth{"ApiKeyAuthMiddleware: ¿Ruta publica o X-Api-Key valida?"}
    CheckAuth -->|"No"| Ret401(["HTTP 401 Unauthorized"])
    CheckAuth -->|"Si"| ModeCheck{"¿Tipo de entrada?"}

    ModeCheck -->|"JSON (POST /api/validations)"| CheckJson{"¿JSON valido, <= 64 KB y MaxDepth <= 16?"}
    CheckJson -->|"No"| Ret400(["HTTP 400 Bad Request"])
    CheckJson -->|"Si"| RunRules

    ModeCheck -->|"Archivo (POST /api/validations/with-file)"| CheckFile{"¿Tamano <= 10 MB y Magic Bytes PDF/JPG/PNG validos?"}
    CheckFile -->|"No"| Ret400File(["HTTP 400 / 413 / 415 Archivo no permitido"])
    CheckFile -->|"Si"| ForensicsStep["Capa 1 Forense en RAM: SHA-256 + Metadatos EXIF/XMP/PDF + pHash"]

    ForensicsStep --> CheckExactDup{"¿SHA-256 o pHash (Hamming <= 5) ya existe en BD?"}
    CheckExactDup -->|"Si"| AddDupErr["Registrar DUPLICATE_EXACT_FILE o DUPLICATE_VISUAL_DOCUMENT"]
    CheckExactDup -->|"No"| MetaCheck["Evaluar Creator/Producer (Photoshop, Canva, iLovePDF) -> Warnings y RiskScore"]
    AddDupErr --> MetaCheck

    MetaCheck --> ExtractQrMrz["Capa 2 Extraccion: Leer QR (SFEP/Cedula) y MRZ TD1 + texto PDF nativo"]
    ExtractQrMrz --> RunRules["Capa 3 Reglas: Normalizar Cedula / Validar RUC+DV, ITBMS 0-7-10-15%, CUFE y Cruce QR/MRZ"]

    RunRules --> CheckCompositeDup["Generar HMAC-SHA256 (Identidad o Factura Compuesta) y verificar duplicidad en BD"]
    CheckCompositeDup --> DisposeMem["Descartar MemoryStream del archivo (nunca toca disco)"]
    DisposeMem --> PersistStep["Persistir auditoria en PostgreSQL (Validacion, DetalleError, AlertasForenses, Huellas)"]

    PersistStep --> CheckDbError{"¿Fallo BD con RequirePersistence=true?"}
    CheckDbError -->|"Si"| Ret500(["HTTP 500 Internal Server Error controlado"])
    CheckDbError -->|"No"| Ret200(["HTTP 200 OK: isValid, riskLevel, riskScore, forensics, errors[], warnings[]"])
```

---

## 3. Arquitectura de la Nueva Interfaz de Carga (`Veridoc.DemoClient`)

La interfaz mantiene su diseño desacoplado en 2 columnas (`Entrada` a la izquierda, `Resultados y Forense` a la derecha) e incorpora la carga de archivos sin ejecutar ninguna regla de negocio en el navegador:

```mermaid
flowchart LR
    subgraph ColIzq ["Columna Izquierda: Entrada de Datos y Archivos"]
        Conn["1. Conexion API (URL Base + X-Api-Key + Healthcheck)"]
        DocSel["2. Selector de Documento (cedula_identidad | factura_comercial)"]
        Tabs["3. Pestanas de Modo: Formulario | JSON Directo | Subir Archivo (PDF/Imagen)"]
        DropZone["Zona Drag and Drop: Factura (1 archivo) o Cedula (Frente + Reverso QR/MRZ)"]
        Presets["Presets de prueba rapida + Validacion UI basica (<= 10 MB, PDF/JPG/PNG)"]
    end

    subgraph ColDer ["Columna Derecha: Diagnostico del Backend"]
        HttpBar["Barra HTTP (Status, CorrelationId, Latencia ms)"]
        Summary["Tarjeta Veredicto (Valido / Valido con Alertas / Invalido)"]
        ForensicCard["Panel Forense (v2.0): Risk Score, SHA-256, pHash, Software EXIF/PDF, Cruce QR/MRZ"]
        ErrTable["Tabla de Errores de Regla (Errors) y Advertencias Forenses (Warnings)"]
        RawAndHist["Visor JSON Exacto + Catalogo de Reglas + Historial PostgreSQL Expandible"]
    end

    ColIzq -->|"fetch() JSON o FormData"| ColDer
```

---

## 4. Modelo Entidad-Relación Actualizado (PostgreSQL / Supabase)

El modelo evoluciona de 4 a **6 tablas** en el esquema `public`, conservando estrictamente la **Ley 81 de 2019**: **no almacena binarios, ni nombres, ni números de cédula, ni montos en claro**; únicamente metadatos de auditoría, severidades y huellas criptográficas/perceptuales irreversibles.

```mermaid
erDiagram
    TIPOS_DOCUMENTO ||--o{ REGLAS_VALIDACION : "tiene configuradas"
    TIPOS_DOCUMENTO |o--o{ VALIDACIONES : "clasifica"
    VALIDACIONES ||--o{ DETALLES_ERROR : "registra errores y warnings"
    VALIDACIONES ||--o{ HUELLAS_DOCUMENTALES : "genera huellas anti-duplicado"
    VALIDACIONES |o--o| REPORTES_FORENSES : "adjunta analisis de archivo"

    TIPOS_DOCUMENTO {
        int Id PK "Identificador autoincremental"
        varchar Codigo UK "cedula_identidad, factura_comercial"
        varchar Nombre "Nombre legible"
        boolean Activo "Estado de disponibilidad"
        timestamptz FechaCreacionUtc "Fecha de registro UTC"
    }

    REGLAS_VALIDACION {
        int Id PK "Identificador autoincremental"
        int TipoDocumentoId FK "Referencia a tipos_documento.Id"
        varchar Codigo "Codigo unico por tipo documental"
        varchar Nombre "Nombre de la regla"
        varchar Descripcion "Descripcion funcional"
        boolean Activa "Indica si esta activa"
    }

    VALIDACIONES {
        int Id PK "Identificador autoincremental"
        int TipoDocumentoId FK "Nullable si tipo no soportado"
        varchar CodigoTipoDocumento "Maximo 64 caracteres"
        boolean EsValido "true si TotalErrores es 0"
        int TotalErrores "Cantidad de errores duros"
        int TotalAdvertencias "Cantidad de alertas forenses (v2.0)"
        varchar NivelRiesgo "Low, Medium, High (v2.0)"
        int PuntajeRiesgo "0 a 100 (v2.0)"
        varchar CorrelationId "Maximo 64 caracteres"
        timestamptz FechaValidacionUtc "Fecha y hora UTC"
    }

    DETALLES_ERROR {
        int Id PK "Identificador autoincremental"
        int ValidacionId FK "Referencia a validaciones.Id ON DELETE CASCADE"
        varchar Campo "Nombre del campo o file.metadata (sin PII)"
        varchar CodigoRegla "Codigo de error o alerta forense"
        varchar Severidad "Error o Warning (v2.0)"
        varchar Mensaje "Detalle legible sin datos sensibles"
    }

    REPORTES_FORENSES {
        int Id PK "Identificador autoincremental (v2.0)"
        int ValidacionId FK "Referencia unica a validaciones.Id ON DELETE CASCADE"
        varchar TipoMimeReal "application/pdf, image/jpeg, image/png"
        bigint TamanoBytes "Tamano del archivo analizado en RAM"
        varchar SoftwareDetectado "Creator/Producer EXIF o PDF (nullable)"
        boolean QrDecodificado "Indica si se leyo codigo QR"
        boolean MrzDecodificado "Indica si se leyo zona MRZ"
        boolean CruceCoincidente "Nullable: resultado del cruce frente vs QR/MRZ"
    }

    HUELLAS_DOCUMENTALES {
        int Id PK "Identificador autoincremental (v2.0)"
        int ValidacionId FK "Referencia a validaciones.Id ON DELETE CASCADE"
        varchar CodigoTipoDocumento "cedula_identidad o factura_comercial"
        varchar TipoHuella "IDENTITY_HMAC, INVOICE_COMPOSITE_HMAC, FILE_SHA256, IMAGE_PHASH"
        varchar ValorHash "Hash hex de 64 chars (SHA-256/HMAC) o 16 chars (pHash)"
        bigint ValorPHashBits "Nullable: entero 64 bits para distancia de Hamming"
        timestamptz FechaRegistroUtc "Fecha de registro UTC"
    }
```

### Índices Clave en `huellas_documentales` (v2.0)
- `IX_huellas_documentales_TipoHuella_ValorHash` (`UNIQUE` filtrado para `FILE_SHA256` e `INVOICE_COMPOSITE_HMAC` en validaciones válidas): garantiza detección en $O(\log n)$ de archivos repetidos y facturas duplicadas.
- `IX_huellas_documentales_TipoHuella_CodigoTipoDocumento`: acelera la comparación de `IMAGE_PHASH` por distancia de Hamming dentro del mismo tipo documental.
