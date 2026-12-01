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

- [ ] **2.1. Ajuste Seguro de Límites HTTP (`Program.cs` y `ValidationsController.cs`)**
  - **Punto crítico:** En `Program.cs`, ajustar `kestrel.Limits.MaxRequestBodySize` a `10_485_760` (10 MB) para permitir el endpoint multipart, y garantizar que `POST /api/validations` conserve explícitamente `[RequestSizeLimit(65_536)]` (64 KB) para no debilitar las rutas JSON.
  - Configurar `FormOptions` (`MultipartBodyLengthLimit = 10_485_760`).

- [ ] **2.2. Contratos DTO v2.0 y Extensión del Esquema SQL**
  - Crear `DTOs/ForensicsReportDto.cs`, `DTOs/ValidationWarningDto.cs` y extender `DTOs/ValidationResponseDto.cs` con `RiskLevel` (`Low`/`Medium`/`High`), `RiskScore` (`0–100`), `Forensics` y `Warnings` (sin romper los campos v1.0).
  - Crear entidad `Models/ReporteForense.cs` y extender `Validacion.cs` (`TotalAdvertencias`, `NivelRiesgo`, `PuntajeRiesgo`) y `DetalleError.cs` (`Severidad`).
  - Actualizar `VeridocDbContext.cs` y `DbInitializer.cs` con `CREATE TABLE IF NOT EXISTS public.reportes_forenses` y `ALTER TABLE ... ADD COLUMN IF NOT EXISTS`.

- [ ] **2.3. Motor Forense en RAM (`Forensics/`)**
  - Crear `Forensics/MagicBytesValidator.cs`: valida firmas reales (`%PDF-`, JPEG `FF D8 FF`, PNG `89 50 4E 47`) antes de invocar cualquier parser; rechaza con `HTTP 415` (`UNSUPPORTED_FILE_SIGNATURE`).
  - Crear `Forensics/FileForensicsService.cs` (`IFileForensicsService`):
    - Lee el `IFormFile` en `MemoryStream` descartable (`using`).
    - Calcula `SHA-256` exacto y consulta `huellas_documentales` (`DUPLICATE_EXACT_FILE`).
    - Extrae metadatos `EXIF/XMP/PDF` (`Creator`, `Producer`, `Software`, `CreationDate`/`ModDate`) y clasifica software sospechoso:
      - Editores visuales de alto riesgo (`Adobe Photoshop`, `GIMP`, `CorelDRAW`) → `Warning` + `+50` riesgo (`High`).
      - Procesadores intermedios (`iLovePDF`, `Canva`, `Smallpdf`) → `Warning` + `+35` riesgo (`Medium`, sin falso rechazo duro).
    - Calcula `pHash` (64 bits) sobre imágenes y compara distancia de Hamming `<= 5` bits contra `huellas_documentales` del mismo tipo documental (`DUPLICATE_VISUAL_DOCUMENT`).

- [ ] **2.4. Endpoint Multipart (`ValidationsController.cs` + `ValidationService.cs`)**
  - Implementar `POST /api/validations/with-file` (`[Consumes("multipart/form-data")]`, `[RequestSizeLimit(10_485_760)]`) aceptando `documentType`, `documentJson` (opcional en Fase 4), `file` (principal/anverso) y `backFile` (reverso opcional para cédula).
  - Orquestar: Validación archivo → Forense en RAM → Reglas de negocio → Cálculo `RiskScore`/`RiskLevel` → Persistencia sin PII ni binarios.

- [ ] **2.5. Nueva Interfaz de Carga en `Veridoc.DemoClient/`**
  - Actualizar `index.html`, `styles.css` y `app.js` (y revisar la meta CSP para permitir `img-src 'self' blob: data:` en vistas previas locales):
    - Añadir pestaña **"Subir Archivo (PDF / Imagen)"** junto a *Formulario* y *JSON Directo*.
    - Zona **Drag & Drop**: 1 archivo para `factura_comercial`; **2 ranuras (Anverso + Reverso QR/MRZ)** para `cedula_identidad`, con validación UI básica (`<= 10 MB`, extensión permitida) y vista previa.
    - Nuevo **Panel Forense** en la columna derecha: Semáforo de Riesgo (`Low`/`Medium`/`High` + barra `0–100`), `SHA-256`, `pHash`, software detectado, tablas separadas de `Errors` vs `Warnings`, bloque de estado QR/MRZ/CUFE e historial expandible.

- [ ] **2.6. Pruebas de Fase 2 (`Veridoc.Tests/`)**
  - Crear `FileForensicsTests.cs` cubriendo casos `#52` a `#58` (PDF falso con bytes `MZ`, archivo > 10 MB, SHA-256 duplicado, EXIF Photoshop `High`, PDF iLovePDF `Medium` con `isValid = true`, duplicado visual pHash Hamming `<= 5`, PDF limpio `Low` sin escritura en disco).
  - Validar manualmente el Checklist `#65` en navegador contra `Veridoc.API`.
  - **Gate de salida:** `dotnet test Veridoc.slnx` 100 % PASS.

---

## FASE 3 — Decodificación QR / MRZ y Cruce Anti-Alteración

**Meta:** Decodificar QR de Facturas SFEP y QR/MRZ TD1 de Cédulas en el reverso, validando dígitos verificadores ICAO y cruzando los datos contra los declarados.  
**Pruebas objetivo:** Casos `#59` a `#63` (**+5 pruebas** → ~63 totales).

### Paquete NuGet a Instalar en `Veridoc.API`
- `ZXing.Net.Bindings.ImageSharp.V3` (decodificación QR/2D 100 % multiplataforma sobre `ImageSharp`).

### Tareas Técnicas Paso a Paso

- [ ] **3.1. Parser MRZ TD1 — Estándar ICAO 9303 (`Extraction/MrzTd1Parser.cs`)**
  - Parsear las 3 líneas de 30 caracteres del formato TD1 (número de documento, fecha nacimiento, sexo, fecha expiración, nacionalidad, apellidos y nombres).
  - Implementar validación matemática de **Check Digits ICAO (pesos 7-3-1 módulo 10)** → reportar `INVALID_MRZ_CHECKSUM` si cualquier dígito fue alterado.

- [ ] **3.2. Decodificador QR (`Extraction/QrAndMrzExtractorService.cs`)**
  - Leer QR desde imagen (JPG/PNG) o imágenes embebidas en PDF (vía `PdfPig`) usando `ZXing.Net` + `ImageSharp`.
  - Para **Factura SFEP:** extraer URL del QR, validar host `dgi-fep.mef.gob.pa`, extraer `chFE` (CUFE) y decodificar RUC/fecha/número embebidos.
  - Para **Cédula (reverso):** extraer payload de QR trasero y/o texto MRZ TD1.
  - **Degradación limpia:** si la foto está borrosa y no logra leer QR/MRZ, marcar `qrDecoded: false` / `mrzDecoded: false` como advertencia informativa, **nunca lanzar HTTP 500**.

- [ ] **3.3. Servicio de Cruce Anti-Alteración (`Extraction/CrossCheckService.cs`)**
  - **Factura:** comparar RUC emisor, número de factura, fecha y/o total declarados contra los datos decodificados del QR/CUFE → `QR_DATA_MISMATCH` (`isValid = false`, `High`).
  - **Cédula:** comparar `numeroCedula` (exacto tras normalización), `fechaNacimiento` (exacto) y nombre/apellidos (normalizado sin tildes con tolerancia menor a ruido OCR) entre frente/declarado y reverso QR/MRZ → `IDENTITY_CROSSCHECK_MISMATCH` (`isValid = false`, `High`).

- [ ] **3.4. Integración y Pruebas de Fase 3**
  - Conectar `QrAndMrzExtractorService` y `CrossCheckService` dentro del flujo de `POST /api/validations/with-file` y poblar `forensics.qrDecoded`, `forensics.mrzDecoded` y `forensics.crossCheckMatched`.
  - Crear `QrAndMrzExtractionTests.cs` cubriendo casos `#59` a `#63`.
  - **Gate de salida:** `dotnet test Veridoc.slnx` 100 % PASS.

---

## FASE 4 — Extracción Automática PDF Nativo y Puertos Externos

**Meta:** Permitir subir una factura electrónica PDF nativa sin digitar manualmente el JSON y dejar listos los puertos desacoplados para OCR Cloud y PAC/DGI.  
**Pruebas objetivo:** Caso `#64` (**64+ pruebas automatizadas** + Checklist `#65` verificado).

### Tareas Técnicas Paso a Paso

- [ ] **4.1. Puertos Desacoplados (`Extraction/`)**
  - Crear interfaz `Extraction/IOcrExtractionProvider.cs` (para futura conexión a Azure Document Intelligence / AWS Textract en imágenes escaneadas).
  - Crear interfaz `Extraction/IDgiVerificationClient.cs` (para futura consulta oficial de CUFE vía PAC autorizado, sin scraping contra CAPTCHA).

- [ ] **4.2. Extractor de Texto PDF Nativo (`Extraction/LocalPdfTextExtractor.cs`)**
  - Usar `UglyToad.PdfPig` para extraer texto seleccionable de facturas electrónicas PDF digitales (CAFE) y parsear `numeroFactura`, `rucEmisor`, `cufe`, `fechaEmision`, `subtotal`, `itbms`, `total` y `moneda`.
  - Si en `POST /api/validations/with-file` no se envía `documentJson`, construir automáticamente el documento a partir del texto extraído del PDF y ejecutar todo el pipeline de reglas + cruce QR/CUFE.

- [ ] **4.3. Cierre, CI y Actualización Documental Final**
  - Implementar Caso `#64` (`LocalPdfTextExtractorTests.cs`).
  - Actualizar `.github/workflows/dotnet-ci.yml` y `README.md` con el nuevo conteo real de pruebas y el flujo v2.0.
  - Actualizar la carpeta `documents/entrega/` (Documento Visión, Documento General, Diagramas y Banco de Preguntas) para reflejar todo lo implementado en v2.0.
  - **Gate final:** `dotnet build Veridoc.slnx --configuration Release` + `dotnet test Veridoc.slnx` 100 % PASS.

---

## Resumen de Orden de Ejecución Sugerido

| Orden | Fase | Dependencias NuGet Nuevas | Impacto en Base de Datos | Pruebas Acumuladas |
| :---: | :--- | :--- | :--- | :---: |
| **1** | Fase 1: Reglas PA + Duplicidad HMAC | Ninguna (100 % .NET nativo) | +1 tabla (`huellas_documentales`) | ~51 |
| **2** | Fase 2: Forense en RAM + UI Carga | `MetadataExtractor`, `PdfPig`, `ImageSharp`, `ImageHash` | +1 tabla (`reportes_forenses`) + columnas riesgo/severidad | ~58 |
| **3** | Fase 3: QR / MRZ + Cruce | `ZXing.Net.Bindings.ImageSharp.V3` | Sin cambios de esquema (usa `reportes_forenses`) | ~63 |
| **4** | Fase 4: Extractor PDF + Puertos | Ninguna (reutiliza `PdfPig`) | Sin cambios de esquema | ~64+ |
