# Documento General del Proyecto — VeriDoc API (v2.0)

| Campo | Detalle |
| :--- | :--- |
| **Proyecto** | VeriDoc API — Plataforma RESTful de Validación Documental, Forense en RAM y Antifraude |
| **Versión del Documento** | 2.0 (Entrega Final) |
| **Institución** | `[Nombre de la Universidad]` |
| **Facultad / Carrera** | `[Facultad / Carrera]` |
| **Asignatura** | `[Nombre de la Asignatura]` |
| **Docente / Asesor** | `[Nombre del Profesor / Asesor]` |
| **Equipo de Desarrollo** | Brandom Arcia, Luis `[Apellido]`, Anthony `[Apellido]` |
| **Fecha de Entrega** | `[DD/MM/AAAA]` |

---

## 1. Resumen Ejecutivo

**VeriDoc API (v2.0)** es un servicio backend RESTful construido en **C# (.NET 10)**, **ASP.NET Core Web API**, **Entity Framework Core 10** y **PostgreSQL 16 (Supabase)**, complementado por una consola web desacoplada y modular (`Veridoc.DemoClient`) y una suite de **102 pruebas automatizadas en xUnit** (`Veridoc.Tests`).

El sistema evoluciona desde un MVP de validación JSON (v1.0) hacia una arquitectura antifraude completa de cuatro capas:
1. **Tubería HTTP endurecida y retroalimentación centralizada (`Middlewares/`, `Feedback/`):** `X-Api-Key` en tiempo constante, Rate Limiting (`60 req/min` por IP), cabeceras defensivas, límites diferenciados (`64 KB` JSON vs `10 MB` multipart) y errores estructurados con `Category` y `ActionHint`.
2. **Capa Forense y de Seguridad de Archivos 100 % en RAM (`Forensics/`):** Magic Bytes, escaneo de malware (`EicarDemo`/`ClamAV`), inspección de contenido activo PDF (`/JavaScript`, `/Launch`, `/OpenAction`, `/EmbeddedFile`), `SHA-256`, `pHash` (Hamming ≤ 5), metadatos `EXIF/XMP/PDF` y cálculo de `RiskScore` (`0–100`).
3. **Extracción y Cruce Anti-Alteración (`Extraction/`):** decodificación QR SFEP y cédula (`ZXing.Net`), parser **MRZ TD1 (ICAO 9303)** con verificación de 4 dígitos de control, `CrossCheckService` con distancia de Levenshtein, extracción automática de PDFs digitales (`LocalPdfTextExtractor`) y puertos desacoplados (`IOcrExtractionProvider`, `IDgiVerificationClient`).
4. **Motor de Reglas Panameñas y Duplicidad Ley-81-Safe (`Validators/`, `Data/`):** 17 reglas de negocio (7 de cédula + 10 de factura), persistencia en 6 tablas en Supabase sin datos personales en claro ni archivos binarios.

---

## 2. Objetivos y Cumplimiento Verificado

| Objetivo / Fase | Meta Definida | Estado Real Verificado |
| :--- | :--- | :--- |
| **Base MVP (v1.0)** | API REST + 2 documentos + 12 reglas + PostgreSQL + DemoClient + ≥ 30 tests | **Cumplido:** 41 pruebas base + CI en GitHub Actions + persistencia cloud en Supabase. |
| **Fase 1 (v2.0)** | Normalización de cédula, RUC+DV DGI, ITBMS `0/7/10/15%`, CUFE/QR y duplicidad `HMAC-SHA256` | **Cumplido (PR #10):** 17 reglas totales + tabla `huellas_documentales` sin PII. |
| **Fase 2 (v2.0)** | `POST /api/validations/with-file` (`<= 10 MB` RAM), Magic Bytes, `SHA-256`, `EXIF/PDF`, `pHash`, UI Drag & Drop | **Cumplido + Extra (PR #9, #11):** Incluye además escáner de malware (`EicarDemo`/`ClamAV`) e inspector de contenido activo PDF. |
| **Fase 3 (v2.0)** | Decodificación QR/MRZ TD1 (ICAO 9303) y cruce anti-alteración | **Cumplido (PR #12):** `QrAndMrzExtractorService`, `MrzTd1Parser` y `CrossCheckService`. |
| **Fase 4 (v2.0)** | Extracción PDF nativo + puertos externos + retroalimentación amigable | **Cumplido + Extra (PR #12):** `LocalPdfTextExtractor`, `IOcrExtractionProvider`, `IDgiVerificationClient`, `Feedback/` y JS modular. |
| **Calidad Total** | Suite automatizada ≥ 95 % acierto y compilación `Release` limpia | **Cumplido:** **102 / 102 pruebas PASS (100 %)** en `558 ms` (`0 errores` de compilación). |

---

## 3. Alcance del Sistema

### 3.1 Funcionalidades Implementadas (v2.0)
- **Validación JSON (`POST /api/validations`, `<= 64 KB`)** y **Validación con Archivos (`POST /api/validations/with-file`, `<= 10 MB` en RAM)**.
- **17 reglas de negocio** (normalización de cédula, `nombreCompleto` o `nombres`/`apellidos`, RUC+DV módulo 11 DGI, ITBMS `0/7/10/15%`, CUFE de 66 caracteres, dominio oficial QR `dgi-fep.mef.gob.pa`, duplicidad `HMAC-SHA256`).
- **Seguridad binaria y forense en RAM:** Magic Bytes (`%PDF-`, JPEG, PNG), escáner de malware (`EicarDemo` / `ClamAV`), bloqueo de PDFs con scripts o acciones peligrosas (`PdfActiveContentInspector`), duplicidad exacta (`FILE_SHA256`) y visual (`IMAGE_PHASH` con Hamming ≤ 5), clasificación de software de edición (`High` para Photoshop/GIMP/CorelDRAW, `Medium` para iLovePDF/Canva/Smallpdf) y separación entre `Errors` y `Warnings`.
- **Lectura QR/MRZ y Extracción PDF:** lectura de QR en imágenes/PDFs, validación de 4 dígitos verificadores MRZ TD1 (ICAO 9303), cruce frente vs. reverso / PDF vs. QR, y autocompletado automático de facturas PDF nativas (`extractedDocument` solo en respuesta HTTP).
- **Sistema de Retroalimentación Unificado:** `ApiErrorResponseDto` incluye `errorCode`, `category`, `message`, `actionHint`, `correlationId` y `timestampUtc`; el cliente web traduce fallos de red, timeout, `401`, `413`, `415`, `429`, `500` y `503` a mensajes discretos en español.

### 3.2 Exclusiones Explícitas (Fuera de Alcance Actual)
- Agentes de IA, LLMs o RAG.
- Certificación legal de documentos o toma automática de decisiones crediticias.
- Almacenamiento de imágenes o PDFs originales en disco, S3 o base de datos (prohibido por diseño Ley 81).
- Scraping contra portales estatales protegidos por CAPTCHA (sustituido por el puerto `IDgiVerificationClient` para PAC autorizado).
- Microservicios distribuidos o gestión multi-tenant de clientes (planificados para etapa comercial).

---

## 4. Requisitos Funcionales y No Funcionales

### 4.1 Requisitos Funcionales Clave (RF)

| ID | Requisito Funcional | Módulos Responsables |
| :--- | :--- | :--- |
| **RF-01** | Verificar estado del servicio (`GET /api/health`) y autenticar rutas protegidas (`X-Api-Key`). | `HealthController`, `ApiKeyAuthMiddleware` |
| **RF-02** | Validar cédulas panameñas con normalización previa, sintaxis oficial, edad ≥ 18, fechas, vigencia y duplicidad `IDENTITY_HMAC`. | `CedulaIdentidadValidator`, `PanamanianCedulaNormalizer`, `ValidationService` |
| **RF-03** | Validar facturas comerciales panameñas: RUC+DV módulo 11 DGI, ITBMS `0/7/10/15%`, suma exacta, CUFE, dominio oficial QR DGI y duplicidad `INVOICE_COMPOSITE_HMAC`. | `FacturaComercialValidator`, `PanamaRucDvValidator`, `PanamaCufeValidator` |
| **RF-04** | Recibir archivos PDF/JPG/PNG (`<= 10 MB`) en RAM, verificar Magic Bytes, escanear malware y bloquear contenido activo peligroso en PDFs. | `ValidationsController`, `MagicBytesValidator`, `IMalwareScannerService`, `PdfActiveContentInspector` |
| **RF-05** | Ejecutar análisis forense (`SHA-256`, `EXIF/XMP/PDF`, `pHash` Hamming ≤ 5) generando `RiskScore` (`0–100`), `RiskLevel` (`Low`/`Medium`/`High`) y `Warnings`. | `FileForensicsService` |
| **RF-06** | Decodificar QR SFEP/cédula y MRZ TD1 (ICAO 9303) y ejecutar cruce anti-alteración (`QR_DATA_MISMATCH`, `IDENTITY_CROSSCHECK_MISMATCH`, `INVALID_MRZ_CHECKSUM`). | `QrAndMrzExtractorService`, `QrPayloadParser`, `MrzTd1Parser`, `CrossCheckService` |
| **RF-07** | Extraer automáticamente campos de facturas PDF digitales cuando no se envían datos manuales y autocompletar la interfaz. | `LocalPdfTextExtractor`, `Veridoc.DemoClient` |
| **RF-08** | Persistir catálogo, auditoría, reportes forenses y huellas irreversibles en 6 tablas PostgreSQL sin PII, y consultar historial (`GET /api/validations/history`). | `VeridocDbContext`, `DbInitializer`, `EfDocumentFingerprintStore` |
| **RF-09** | Entregar retroalimentación clara y accionable ante errores de archivo, red, base de datos (`HTTP 503`) o formato. | `ApiErrorFactory`, `FeedbackMessages`, `Veridoc.DemoClient/js/feedback/` |

### 4.2 Requisitos No Funcionales (RNF)

| ID | Atributo | Control Implementado y Verificado |
| :--- | :--- | :--- |
| **RNF-01** | Seguridad HTTP y Binaria | `FixedTimeEquals`, Rate Limiter (`60 req/min/IP`), Kestrel `AddServerHeader=false`, `64 KB` en JSON y `10 MB` en multipart, `MaxDepth=16`, límite de píxeles (`64 MP` / `12,000 px`), anti-Log Injection y escáner EICAR/ClamAV. |
| **RNF-02** | Privacidad (Ley 81 de 2019) | Archivos descartados en `MemoryStream` (`using`); cero PII en logs y BD; uso exclusivo de `HMAC-SHA256`, `SHA-256` y `pHash`. |
| **RNF-03** | Rendimiento | Validadores `Singleton`, `[GeneratedRegex]` con timeout anti-ReDoS (`250 ms`), aritmética `decimal`, suite de 102 pruebas ejecutada en `558 ms`. |
| **RNF-04** | Extensibilidad | Patrón Strategy (`IDocumentValidator`), almacén desacoplado (`IDocumentFingerprintStore`) y puertos listos (`IOcrExtractionProvider`, `IDgiVerificationClient`, `IMalwareScannerService`). |
| **RNF-05** | Portabilidad Cloud | `PostgresConnectionStringHelper` soporta URI Supabase con `SSL Mode=Require` y `MaxAutoPrepare=0` para Supavisor (puerto 6543); DDL idempotente con `ALTER TABLE ... ADD COLUMN IF NOT EXISTS`. |

---

## 5. Especificación de las 17 Reglas de Negocio

### 5.1 Cédula de Identidad (`cedula_identidad` — 7 Reglas)
1. `REQUIRED_FIELD`: `numeroCedula`, `nombreCompleto` (o `nombres` + `apellidos`), `fechaNacimiento`, `fechaExpedicion`, `fechaExpiracion`, `nacionalidad`.
2. `INVALID_CEDULA_FORMAT`: normalización previa de ceros a la izquierda (`08-0800-00123 → 8-800-123`) y formato panameño (`1–13`, `AV`, `PI`, `PE`, `E`, `N`).
3. `INVALID_BIRTH_DATE`: formato `YYYY-MM-DD`, no futura y edad ≤ 120 años.
4. `UNDERAGE_HOLDER`: titular ≥ 18 años cumplidos.
5. `INCONSISTENT_ISSUE_EXPIRY_DATES`: `fechaExpedicion > fechaNacimiento` (no futura) y `fechaExpiracion > fechaExpedicion`.
6. `DOCUMENT_EXPIRED`: `fechaExpiracion ≥ fecha actual`.
7. `DUPLICATE_DOCUMENT_DETECTED`: verificación `IDENTITY_HMAC` contra `huellas_documentales`.

### 5.2 Factura Comercial (`factura_comercial` — 10 Reglas)
1. `REQUIRED_FIELD`: `numeroFactura`, `rucEmisor`, `nombreCliente`, `fechaEmision`, `fechaVencimiento`, `subtotal`, `itbms`, `total`, `moneda`.
2. `INVALID_FORMAT`: `FAC-\d{4,10}`, RUC válido, `nombreCliente` ≥ 3 chars y moneda `USD` o `PAB`.
3. `INVALID_RUC_DV`: validación matemática Módulo 11 de la DGI cuando se provee `dv` o sufijo `DV XX`.
4. `OUT_OF_RANGE_AMOUNT`: `subtotal > 0`, `itbms ≥ 0`, `total > 0`.
5. `INCONSISTENT_TOTAL`: `subtotal + itbms = total` con `MidpointRounding.AwayFromZero` a 2 decimales.
6. `INCONSISTENT_TAX_RATE`: tasas fiscales panameñas **`0%`, `7%`, `10%` o `15%`** (±0.01).
7. `INCONSISTENT_INVOICE_DATES`: formato `YYYY-MM-DD`, `fechaEmision` no futura y `fechaVencimiento ≥ fechaEmision`.
8. `INVALID_CUFE_FORMAT`: exactamente 66 caracteres iniciando con `FE` (`^FE\d{2}[0-9A-Z]{62}$`).
9. `INVALID_DGI_QR_DOMAIN`: URL HTTPS estrictamente en `dgi-fep.mef.gob.pa` (y coincidencia con `chFE` → `QR_DATA_MISMATCH`).
10. `DUPLICATE_INVOICE_COMPOSITE`: verificación `INVOICE_COMPOSITE_HMAC` (`rucNormalizado|numeroFactura|fechaEmision|total`).

---

## 6. Stack Tecnológico y Contratos REST

### 6.1 Stack y Dependencias NuGet Verificadas

| Capa | Tecnología / Paquete | Versión | Propósito |
| :--- | :--- | :---: | :--- |
| Runtime y API | C# / ASP.NET Core Web API | `.NET 10.0` | Servicio RESTful, Kestrel endurecido, Rate Limiting nativo |
| Persistencia | `Npgsql.EntityFrameworkCore.PostgreSQL` | `10.0.3` | EF Core 10 + PostgreSQL 16 (Supabase) |
| Documentación | `Microsoft.AspNetCore.OpenApi` + `Swashbuckle.AspNetCore` | `10.0.12` / `10.3.1` | OpenAPI v1 y Swagger UI con esquema `X-Api-Key` |
| PDF y Forense | `PdfPig` (`UglyToad.PdfPig`) | `0.1.16` | Metadatos PDF, contenido activo y extracción de texto nativo |
| Metadatos Imagen | `MetadataExtractor` | `2.9.3` | Lectura EXIF / XMP / IPTC (Photoshop, GIMP, Canva, etc.) |
| Imagen y pHash | `SixLabors.ImageSharp` + `CoenM.ImageSharp.ImageHash` | `3.1.12` / `1.3.6` | Control de dimensiones, decodificación segura y `pHash` 64 bits |
| Códigos QR | `ZXing.Net.Bindings.ImageSharp.V3` | `0.16.20` | Decodificación QR multiplataforma en imágenes y PDFs |
| Frontend Demo | HTML5 + CSS3 + JS Modular (`Veridoc.DemoClient/js/`) | Vanilla | Drag & Drop, feedback amigable, sin frameworks externos |
| Pruebas y CI | `xUnit` (`2.9.3`) + GitHub Actions (`ubuntu-latest`) | `.NET 10.0` | **102 pruebas automatizadas** en cada `push` y `pull_request` |

### 6.2 Endpoints REST

| Método | Ruta | Auth | Límite | Códigos HTTP |
| :--- | :--- | :---: | :---: | :--- |
| `GET` | `/api/health` | Público | — | `200` |
| `POST` | `/api/validations` | `X-Api-Key` | `64 KB` JSON | `200`, `400`, `401`, `429`, `500` |
| `POST` | `/api/validations/with-file` | `X-Api-Key` | `10 MB` Multipart | `200`, `400`, `401`, `413`, `415`, `429`, `500`, `503` |
| `GET` | `/api/validations/document-types` | `X-Api-Key` | — | `200`, `401`, `429` |
| `GET` | `/api/validations/history?limit=20` | `X-Api-Key` | `1..100` | `200`, `401`, `429`, `500`, `503` |

---

## 7. Registro de Decisiones de Arquitectura (ADR-001 a ADR-010)

| ADR | Decisión Arquitectónica | Impacto |
| :--- | :--- | :--- |
| **ADR-001** | Monolito modular en ASP.NET Core (.NET 10) | Simplicidad operativa, bajas latencias y separación clara por carpetas. |
| **ADR-002** | Recepción polimórfica `JsonElement` + Patrón Strategy (`IDocumentValidator`) | Extensible a nuevos documentos sin modificar controladores ni provocar 500 por tipos erróneos. |
| **ADR-003** | Modelo híbrido de reglas (C# compilado + catálogo en Supabase) | Pruebas deterministas rápidas con trazabilidad relacional automática (`DbInitializer`). |
| **ADR-004** | Minimización de datos y cero persistencia binaria (Ley 81 de 2019) | Archivos procesados en `MemoryStream` descartable; BD solo guarda metadatos y hashes. |
| **ADR-005** | Autenticación `X-Api-Key` en tiempo constante (`FixedTimeEquals`) | Mitiga *timing attacks* manteniendo integración directa. |
| **ADR-006** | Cliente web externo desacoplado (`Veridoc.DemoClient`) | Demuestra consumo real vía CORS/Fetch sin duplicar reglas en el navegador. |
| **ADR-007** | Endpoints duales con límites aislados (`64 KB` JSON vs `10 MB` multipart) | Protege rutas JSON contra DoS mientras habilita análisis de archivos seguros. |
| **ADR-008** | Capa forense con severidades (`Errors` vs `Warnings` + `RiskScore`) | Evita falsos rechazos automáticos ante PDFs legítimos recomprimidos (`iLovePDF`, `Canva`). |
| **ADR-009** | Detección de duplicados mediante `HMAC-SHA256` normalizado | Protege contra tablas arcoíris sobre cédulas/RUCs panameños con clave secreta en servidor. |
| **ADR-010** | Validación fiscal PA local y decodificación QR/MRZ + puertos externos | Precisión offline sin CAPTCHAs, listo para OCR Cloud y PAC en fase comercial. |

---

## 8. Cobertura de Pruebas y Contribución Real del Equipo (Git)

### 8.1 Desglose de las 102 Pruebas Automatizadas (`Veridoc.Tests` — `558 ms` en Release)
- `CedulaIdentidadValidatorTests.cs` (14 ejecuciones): formatos válidos, faltantes, edad, vigencia y fechas.
- `FacturaComercialValidatorTests.cs` (14 ejecuciones): ITBMS, formatos, límites, suma aritmética y fechas.
- `ValidationPipelineAndEdgeCasesTests.cs` (13 ejecuciones): pipeline, `400`/`401`/`500`, Supabase URI, anti-Log Injection, anti-Overflow y anti-ReDoS.
- `Phase1FiscalAndDuplicateTests.cs` (20 ejecuciones): normalización de cédula, duplicidad HMAC, ITBMS `10%/15%/12%`, 8 tipos de RUC+DV DGI, CUFE, QR phishing y cero PII.
- `FileForensicsTests.cs` (15 ejecuciones): Magic Bytes, límite > 10 MB, malware EICAR, PDF activo (`/JavaScript`, `/OpenAction`, `/Launch`), `SHA-256`, Photoshop/iLovePDF, `pHash` Hamming y PDF limpio.
- `QrAndMrzExtractionTests.cs` (11 ejecuciones): QR SFEP, alteración `QR_DATA_MISMATCH`, MRZ TD1 ICAO 9303, dígitos verificadores alterados y cruce con nombre modificado.
- `LocalPdfTextExtractorTests.cs` (4 ejecuciones): extracción automática de PDF nativo, degradación en PDF escaneado y puertos OCR/DGI.
- `FeedbackSystemTests.cs` (11 ejecuciones): `ApiErrorFactory`, `FeedbackMessages`, `HTTP 503` sin BD y respuestas amigables en `400`/`401`/`413`/`415`.

### 8.2 Distribución Real Verificada en Pull Requests

| Integrante | Rama / PRs en GitHub | Módulos Desarrollados |
| :--- | :--- | :--- |
| **Brandom Arcia** | `Brandon` (PRs #3–#7, #9–#10) | Arquitectura base v1.0, middlewares de seguridad, Supabase/CI, rediseño UI Drag & Drop, **Fase 1 v2.0** (normalizador, RUC+DV, ITBMS `0/7/10/15%`, CUFE/QR, `HMAC-SHA256` y `huellas_documentales`) y pulido final UI/docs. |
| **Luis `[Apellido]`** | `Luis` (PR #11) | **Fase 2 v2.0** (`POST /api/validations/with-file`, `MagicBytesValidator`, `FileForensicsService`, `SHA-256`, `pHash`, `EXIF/XMP/PDF`, `reportes_forenses`), **escáner de malware en RAM (`EicarDemo`/`ClamAv`)**, **`PdfActiveContentInspector`**, `FileForensicsTests` y guía de pruebas de seguridad. |
| **Anthony `[Apellido]`** | `anthony_dev` (PRs #8, #12) | Documentación v2.0, **Fase 3** (`MrzTd1Parser`, `QrPayloadParser`, `QrAndMrzExtractorService`, `CrossCheckService`, `QrAndMrzExtractionTests`), **Fase 4** (`LocalPdfTextExtractor`, puertos OCR/DGI, `LocalPdfTextExtractorTests`), módulo **`Feedback/`**, modularización de `Veridoc.DemoClient/js/` y `FeedbackSystemTests`. |
