# VeriDoc v2.0 — Guía de Trabajo e Implementación por Fases

**Base:** MVP v1.0 (`41/41` pruebas en verde en `Veridoc.Tests`)  
**Objetivo:** Implementar **VeriDoc v2.0** (Reglas Fiscales PA + Duplicidad HMAC + Capa Forense en RAM + QR/MRZ + Extracción PDF + Nueva Interfaz de Carga) de forma incremental, verificable y sin romper la compatibilidad de v1.0.  
**Referencias oficiales:** `Veridoc_Contexto.md`, `Veridoc_ADR_y_Planificacion.md`, `Veridoc_Arquitectura_y_Diagramas.md`, `Veridoc_Matriz_Casos_De_Prueba.md`.

---

## 0. Reglas de Oro Antes de Empezar

1. **Retrocompatibilidad garantizada:** `POST /api/validations` (JSON `<= 64 KB`) y las 41 pruebas actuales siguen funcionando en todo momento (con la actualización documentada del Caso `#26` al habilitar `15%` de ITBMS).
2. **Privacidad estricta (Ley 81 de 2019):** Cero archivos guardados en disco o BD (`MemoryStream` descartable en RAM), cero cédulas/RUCs/montos en claro en logs o tablas; toda detección de duplicados usa `HMAC-SHA256`, `SHA-256` o `pHash`.
3. **Evolución segura en Supabase:** Toda alteración a tablas existentes (`validaciones`, `detalles_error`) debe usar SQL idempotente (`ALTER TABLE ... ADD COLUMN IF NOT EXISTS`) en `DbInitializer.cs` para no romper entornos ya creados.
4. **Verificación por fase:** No se avanza a la fase siguiente hasta ejecutar `dotnet build Veridoc.slnx` y `dotnet test Veridoc.slnx` al 100 % en verde.

---

## FASE 1 — Reglas Fiscales de Panamá (DGI/SFEP) y Duplicidad HMAC (JSON)

**Meta:** Fortalecer el motor JSON actual (`POST /api/validations`) y sumar la detección de duplicados Ley-81-safe en PostgreSQL.  
**Pruebas objetivo:** Casos `#42` a `#51` (**+10 pruebas** → ~51 totales).

### Tareas Técnicas Paso a Paso

- [x] **1.1. Configuración y Secretos de Huellas (`appsettings.json` / `appsettings.Development.json`)**
  - Agregar sección `"Security": { "FingerprintHmacKey": "" }` en `appsettings.json` (vacío en Git) y clave local de desarrollo en `appsettings.Development.json`.
  - Crear `Services/IFingerprintService.cs` y `Services/FingerprintService.cs` para generar `HMAC-SHA256` en hexadecimal (64 chars) de forma determinista y sin exponer PII.

- [x] **1.2. Normalización y Fortalecimiento de Cédula (`Validators/`)**
  - Crear `Validators/PanamanianCedulaNormalizer.cs`: elimina ceros a la izquierda por segmento (`08-0800-00123 → 8-800-123`, `01-AV-0012-00345 → 1-AV-12-345`).
  - Actualizar `CedulaIdentidadValidator.cs`:
    - Normalizar `numeroCedula` antes de aplicar el regex oficial.
    - Admitir `nombreCompleto` **o** la dupla `nombres` + `apellidos` (manteniendo retrocompatibilidad con v1.0).

- [x] **1.3. Reglas Fiscales Panameñas DGI / SFEP (`Validators/`)**
  - Crear `Validators/PanamaRucDvValidator.cs`: algoritmo oficial módulo 11 de la DGI (Persona Natural, Jurídica, `NT`, `PE`, `E`, `N`, `AV`, `PI`).
  - Crear `Validators/PanamaCufeValidator.cs`: valida estructura oficial del **CUFE** (`FE...`, 66 caracteres) y dominio oficial QR DGI (`https://dgi-fep.mef.gob.pa/...`, reportando `INVALID_DGI_QR_DOMAIN` si apunta a otro dominio).
  - Actualizar `FacturaComercialValidator.cs`:
    - Ampliar tasas de ITBMS aceptadas a **`0%`, `7%`, `10%` y `15%`** (con tolerancia `±0.01`).
    - Validar `dv` cuando esté presente en `rucEmisor` o campo `dv` (`INVALID_RUC_DV`).
    - Validar `cufe` y `qrUrl` cuando se incluyan en el documento JSON.

- [x] **1.4. Persistencia de Huellas Documentales (`Models/`, `Data/`, `Services/`)**
  - Crear entidad `Models/HuellaDocumental.cs` (`Id`, `ValidacionId`, `CodigoTipoDocumento`, `TipoHuella`, `ValorHash`, `ValorPHashBits`, `FechaRegistroUtc`).
  - Mapear `huellas_documentales` y sus índices en `Data/VeridocDbContext.cs` y agregar el DDL idempotente en `Data/DbInitializer.cs`.
  - Integrar en `ValidationService.cs`:
    - `IDENTITY_HMAC` sobre cédula normalizada → reportar `DUPLICATE_DOCUMENT_DETECTED` si ya existe.
    - `INVOICE_COMPOSITE_HMAC` sobre `rucNormalizado|numeroFactura|fechaEmision|total:F2` → reportar `DUPLICATE_INVOICE_COMPOSITE` si ya existe.

- [x] **1.5. Pruebas de Fase 1 (`Veridoc.Tests/`)**
  - Actualizar Caso `#26` en `FacturaComercialValidatorTests.cs` (probar tasa inválida `12%` en lugar de `15%`).
  - Implementar casos `#42` a `#51` (normalización, duplicidad con ceros a la izquierda, ITBMS 10%/15%/12%, RUC+DV, CUFE, dominio QR falso, llave compuesta de factura y verificación de cero PII en `huellas_documentales`).
  - **Gate de salida:** `dotnet test Veridoc.slnx` 100 % PASS (`61/61` ejecuciones en `157 ms`).

---

## FASE 2 — Capa Forense de Archivos en RAM + Nueva UI Drag & Drop

**Meta:** Habilitar `POST /api/validations/with-file` (`<= 10 MB`), análisis forense sin escribir en disco, `RiskScore`/`Warnings` y nueva interfaz de carga en `Veridoc.DemoClient`.  
**Pruebas objetivo:** Casos `#52` a `#58` + Checklist `#65` (**+7 pruebas automatizadas** → ~58 totales).

### Paquetes NuGet a Instalar en `Veridoc.API`
- `MetadataExtractor` (lectura EXIF / XMP / IPTC de imágenes).
- `UglyToad.PdfPig` (metadatos `Creator`/`Producer`/fechas y estructura PDF en C# puro).
- `SixLabors.ImageSharp` (validación segura de dimensiones y decodificación de imágenes).
- `CoenM.ImageSharp.ImageHash` (`pHash` de 64 bits y cálculo de distancia de Hamming).

### Tareas Técnicas Paso a Paso

- [x] **2.1. Ajuste Seguro de Límites HTTP (`Program.cs` y `ValidationsController.cs`)**
  - **Punto crítico:** En `Program.cs`, ajustar `kestrel.Limits.MaxRequestBodySize` a `10_551_296` (~10 MB) para permitir el endpoint multipart, y garantizar que `POST /api/validations` conserve explícitamente `[RequestSizeLimit(65_536)]` (64 KB) para no debilitar las rutas JSON.
  - Configurar `FormOptions` (`MultipartBodyLengthLimit = 10_551_296`).

- [x] **2.2. Contratos DTO v2.0 y Extensión del Esquema SQL**
  - Crear `DTOs/ForensicsReportDto.cs`, `DTOs/ValidationWarningDto.cs` y extender `DTOs/ValidationResponseDto.cs` con `RiskLevel` (`Low`/`Medium`/`High`), `RiskScore` (`0–100`), `Forensics` y `Warnings` (sin romper los campos v1.0).
  - Crear entidad `Models/ReporteForense.cs` y extender `Validacion.cs` (`TotalAdvertencias`, `NivelRiesgo`, `PuntajeRiesgo`) y `DetalleError.cs` (`Severidad`).
  - Actualizar `VeridocDbContext.cs` y `DbInitializer.cs` con `CREATE TABLE IF NOT EXISTS public.reportes_forenses` y `ALTER TABLE ... ADD COLUMN IF NOT EXISTS`.

- [x] **2.3. Motor Forense en RAM (`Forensics/`)**
  - Crear `Forensics/MagicBytesValidator.cs`: valida firmas reales (`%PDF-`, JPEG `FF D8 FF`, PNG `89 50 4E 47`) antes de invocar cualquier parser; rechaza con `HTTP 415` (`UNSUPPORTED_FILE_SIGNATURE`).
  - Extra implementado (PR #11): escáner de malware en RAM (`EicarDemoMalwareScannerService` / `ClamAvMalwareScannerService`) e inspector de contenido activo PDF (`PdfActiveContentInspector`).
  - Crear `Forensics/FileForensicsService.cs` (`IFileForensicsService`): `MemoryStream` descartable, `SHA-256` exacto (`DUPLICATE_EXACT_FILE`), metadatos `EXIF/XMP/PDF` (`High`/`Medium` sin falso rechazo duro) y `pHash` 64 bits con distancia de Hamming `<= 5` (`DUPLICATE_VISUAL_DOCUMENT`).

- [x] **2.4. Endpoint Multipart (`ValidationsController.cs` + `ValidationService.cs`)**
  - Implementar `POST /api/validations/with-file` (`[Consumes("multipart/form-data")]`, `[RequestSizeLimit(10_551_296)]`) aceptando `documentType`, `documentJson`, `file` y `backFile`.

- [x] **2.5. Nueva Interfaz de Carga en `Veridoc.DemoClient/`**
  - Rediseño limpio y modular (`js/config.js`, `js/feedback/`, `js/api/`, `js/ui/`, `js/app.js`) con Drag & Drop (1 ranura Factura / 2 ranuras Anverso-Reverso Cédula), panel forense, estado de seguridad/lectura automática, enlace seguro a DGI y `SHA-256` en detalles técnicos.

- [x] **2.6. Pruebas de Fase 2 (`Veridoc.Tests/`)**
  - `FileForensicsTests.cs` cubriendo casos `#52` a `#58`, malware EICAR y PDF con contenido activo.
  - **Gate de salida:** `dotnet test` 100 % PASS.

---

## FASE 3 — Decodificación QR / MRZ y Cruce Anti-Alteración

**Meta:** Decodificar QR de Facturas SFEP y QR/MRZ TD1 de Cédulas en el reverso, validando dígitos verificadores ICAO y cruzando los datos contra los declarados.  
**Pruebas objetivo:** Casos `#59` a `#63`.

### Paquete NuGet Instalado en `Veridoc.API`
- `ZXing.Net.Bindings.ImageSharp.V3` (decodificación QR/2D 100 % multiplataforma sobre `ImageSharp`).

### Tareas Técnicas Paso a Paso

- [x] **3.1. Parser MRZ TD1 — Estándar ICAO 9303 (`Extraction/MrzTd1Parser.cs`)**
  - Parseo de 3 líneas de 30 caracteres y validación de los 4 dígitos de control ICAO (pesos 7-3-1 módulo 10 → `INVALID_MRZ_CHECKSUM`).

- [x] **3.2. Decodificador QR (`Extraction/QrAndMrzExtractorService.cs`, `Extraction/QrPayloadParser.cs`)**
  - Lectura de QR desde JPG/PNG o imágenes embebidas en PDF con degradación limpia ante fotos borrosas (sin HTTP 500).

- [x] **3.3. Servicio de Cruce Anti-Alteración (`Extraction/CrossCheckService.cs`)**
  - Cruce de factura (`QR_DATA_MISMATCH`) y de cédula con distancia de Levenshtein (`IDENTITY_CROSSCHECK_MISMATCH`).

- [x] **3.4. Integración y Pruebas de Fase 3**
  - `QrAndMrzExtractionTests.cs` cubriendo casos `#59` a `#63` en verde.

---

## FASE 4 — Extracción Automática PDF Nativo y Puertos Externos

**Meta:** Permitir subir una factura electrónica PDF nativa sin digitar manualmente el JSON y dejar listos los puertos desacoplados para OCR Cloud y PAC/DGI.  
**Pruebas objetivo:** Caso `#64` + sistema de Feedback (`102/102` pruebas totales PASS en Release).

### Tareas Técnicas Paso a Paso

- [x] **4.1. Puertos Desacoplados (`Extraction/`)**
  - `IOcrExtractionProvider` (`NullOcrExtractionProvider`) e `IDgiVerificationClient` (`NullDgiVerificationClient`).

- [x] **4.2. Extractor de Texto PDF Nativo (`Extraction/LocalPdfTextExtractor.cs`)**
  - Extracción en RAM de `numeroFactura`, `rucEmisor`, `dv`, `cufe`, `qrUrl`, `fechaEmision`, `subtotal`, `itbms`, `total` y `moneda` + autocompletado en `Veridoc.DemoClient` (`extractedDocument` solo en respuesta HTTP, nunca persistido).

- [x] **4.3. Cierre, CI y Actualización Documental del Repositorio**
  - `LocalPdfTextExtractorTests.cs` (Caso `#64`) y `FeedbackSystemTests.cs` (11 pruebas) verificados en Release (`102/102` PASS en `558 ms`).
  - `README.md`, `Veridoc_Matriz_Casos_De_Prueba.md` y `.github/workflows/dotnet-ci.yml` sincronizados.
- [x] **4.4. Actualización final de `documents/entrega/` (Fase D) y verificación End-to-End en vivo (Fase E: `9/9` escenarios HTTP + seguridad PDF/EICAR PASS; catálogo vivo: `9` reglas cédula + `11` reglas factura = `20` reglas).**

---

## Resumen de Orden de Ejecución Sugerido

| Orden | Fase | Dependencias NuGet Nuevas | Impacto en Base de Datos | Pruebas Acumuladas |
| :---: | :--- | :--- | :--- | :---: |
| **1** | Fase 1: Reglas PA + Duplicidad HMAC | Ninguna (100 % .NET nativo) | +1 tabla (`huellas_documentales`) | ~51 |
| **2** | Fase 2: Forense en RAM + UI Carga | `MetadataExtractor`, `PdfPig`, `ImageSharp`, `ImageHash` | +1 tabla (`reportes_forenses`) + columnas riesgo/severidad | ~58 |
| **3** | Fase 3: QR / MRZ + Cruce | `ZXing.Net.Bindings.ImageSharp.V3` | Sin cambios de esquema (usa `reportes_forenses`) | ~63 |
| **4** | Fase 4: Extractor PDF + Puertos | Ninguna (reutiliza `PdfPig`) | Sin cambios de esquema | ~64+ |
