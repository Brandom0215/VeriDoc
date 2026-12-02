# Documento Narrativo del Proyecto y Banco de Preguntas — VeriDoc API (v2.0)

| Campo | Detalle |
| :--- | :--- |
| **Proyecto** | VeriDoc API — Plataforma RESTful de Validación Documental, Forense en RAM y Antifraude |
| **Versión del Documento** | 2.0 (Entrega Final y Guía de Defensa Oral) |
| **Institución** | `[Nombre de la Universidad]` |
| **Facultad / Carrera** | `[Facultad / Carrera]` |
| **Asignatura** | `[Nombre de la Asignatura]` |
| **Docente / Asesor** | `[Nombre del Profesor / Asesor]` |
| **Equipo de Desarrollo** | Brandom Arcia, Luis `[Apellido]`, Anthony `[Apellido]` |
| **Fecha de Entrega** | `[DD/MM/AAAA]` |

---

# PARTE I — DOCUMENTO NARRATIVO DEL PROYECTO

## 1. Historia y Evolución del Proyecto (De MVP v1.0 a VeriDoc v2.0)

**VeriDoc API** nació al identificar un cuello de botella real y cotidiano en trámites financieros, contables y administrativos de Panamá: la revisión manual de documentos clave como **cédulas de identidad** y **facturas comerciales**. A partir de una consulta exploratoria con una profesional de evaluación de expedientes bancarios, confirmamos que gran parte del tiempo operativo se consume comprobando requisitos repetitivos —formatos, mayoría de edad, vigencia, consistencia aritmética de impuestos y detección de alteraciones— antes de que un trámite pueda avanzar.

En lugar de quedarnos en un prototipo básico, el equipo ejecutó una evolución disciplinada en dos grandes etapas:
- **Etapa 1 (MVP v1.0):** Construimos una API REST monolítica modular en **C# (.NET 10)** y **PostgreSQL (Supabase)** con 12 reglas deterministas, seguridad HTTP (`X-Api-Key`, `RateLimiter`, cabeceras defensivas, `X-Correlation-Id`), un cliente desacoplado y 41 pruebas automatizadas con CI en GitHub Actions.
- **Etapa 2 (VeriDoc v2.0 — 4 Fases Integradas por Pull Requests):** Llevamos la plataforma a un nivel antifraude y forense completo, incorporando reglas fiscales oficiales de la DGI de Panamá, detección de duplicados criptográficos (`HMAC-SHA256`), análisis forense y escaneo de malware/PDF activo **100 % en memoria RAM**, decodificación QR/MRZ TD1 con cruce anti-alteración, extracción automática de facturas PDF nativas, un sistema centralizado de retroalimentación amigable y una interfaz web fintech modular con carga **Drag & Drop**.

## 2. Narrativa Funcional de Extremo a Extremo

Cuando un analista usa **`Veridoc.DemoClient`** (o cuando un sistema ERP/fintech consume directamente **`Veridoc.API`**), puede validar documentos por dos vías complementarias:
- **`POST /api/validations`** (`application/json`, límite estricto de `64 KB`) para integraciones puramente estructuradas.
- **`POST /api/validations/with-file`** (`multipart/form-data`, límite aislado de `10 MB`) para adjuntar facturas en PDF/JPG/PNG o fotografías de cédula (Anverso y Reverso QR/MRZ).

En cada solicitud, la tubería de seguridad (`GlobalExceptionMiddleware` → `SecurityHeadersMiddleware` → `CORS` → `RateLimiter` → `ApiKeyAuthMiddleware`) valida la credencial en tiempo constante (`FixedTimeEquals`), limita abuso a `60 req/min` por IP y sanitiza `X-Correlation-Id` contra *Log Injection*.

Cuando llega un archivo, entra en acción nuestra **Capa Forense en RAM (`FileForensicsService`)**: sin escribir jamás un solo byte en disco, verifica los *Magic Bytes* reales (`%PDF-`, JPEG, PNG), pasa el buffer por el **escáner de malware** (`EicarDemo` o cliente TCP `ClamAV`) e inspecciona diccionarios internos del PDF (`PdfActiveContentInspector`) para bloquear scripts peligrosos (`/JavaScript`, `/Launch`, `/OpenAction`, `/EmbeddedFile`) antes de cualquier otro procesamiento. A continuación calcula `SHA-256` (duplicado exacto), `pHash` de 64 bits con distancia de Hamming ≤ 5 (duplicado visual en capturas o recomprimidos) y analiza metadatos `EXIF/XMP/PDF` diferenciando **errores duros (`Errors`)** de **alertas forenses (`Warnings` + `RiskScore 0–100`)** para evitar falsos rechazos en PDFs legítimos comprimidos con herramientas como `iLovePDF`.

Si el usuario sube una factura electrónica PDF digital sin llenar el formulario, **`LocalPdfTextExtractor`** (`PdfPig`) lee automáticamente los campos en RAM y los autocompleta en la interfaz. Luego el motor Strategy (`IDocumentValidator`) aplica **17 reglas de negocio panameñas** (normalización de cédula, algoritmo DGI Módulo 11 de RUC+DV, ITBMS `0/7/10/15%`, CUFE de 66 caracteres y dominio oficial QR `dgi-fep.mef.gob.pa`) junto con control de duplicidad `HMAC-SHA256`. Finalmente, **`QrAndMrzExtractorService` + `MrzTd1Parser` + `CrossCheckService`** decodifican el QR SFEP o la zona MRZ TD1 (ICAO 9303 con 4 dígitos verificadores) y cruzan los datos contra los declarados para detectar alteraciones visuales del plástico o del PDF.

Todo se audita en **6 tablas de PostgreSQL en Supabase** (`tipos_documento`, `reglas_validacion`, `validaciones`, `detalles_error`, `huellas_documentales` y `reportes_forenses`) respetando estrictamente la **Ley 81 de 2019 de Panamá**: cero datos personales en claro y cero archivos guardados. El resultado está respaldado por **102 pruebas automatizadas en xUnit (100 % PASS en `558 ms` en modo Release)**.

---

# PARTE II — BANCO DE PREGUNTAS Y RESPUESTAS PARA DEFENSA

---

## 1. Problema y Solución

### 1.a. ¿Qué problema concreto resuelve su sistema y quién lo sufre hoy?
VeriDoc resuelve dos problemas críticos en procesos administrativos, contables y financieros de Panamá:
1. **La validación manual, lenta y propensa a error** de datos de cédulas y facturas comerciales (formatos, mayoría de edad, vigencia, cálculo exacto de ITBMS `0/7/10/15%` y dígito verificador del RUC).
2. **El fraude y reproceso documental silencioso:** facturas cargadas dos veces (como PDF y luego escaneadas), archivos editados visualmente con Photoshop o manipulados en su texto respecto al código QR de la DGI o al reverso MRZ de una cédula, y PDFs maliciosos con scripts embebidos.

Hoy lo sufren **PYMES, despachos contables, cooperativas, financieras, fintechs y oficiales de cumplimiento/crédito** que procesan documentos a diario sin un filtro técnico centralizado ni trazabilidad compatible con la Ley 81 de 2019.

### 1.b. ¿Cómo se resolvía ese problema antes de su software?
Mediante revisión visual manual ("a ojo" y calculadora), hojas de cálculo frágiles sin integración ni control de duplicados, o validaciones parciales repetidas en cada pantalla sin análisis forense de archivos, sin verificación de dígitos de control (DGI/ICAO) y exponiendo copias de cédulas y facturas en correos, carpetas compartidas o bases de datos sin minimización de datos.

### 1.c. Si tuvieran que explicarle el proyecto a un cliente en 30 segundos, ¿qué le dirían?
> *"VeriDoc es una API de verificación documental y antifraude diseñada para Panamá. Puedes enviar datos en JSON o subir directamente una factura PDF o la foto de una cédula, y en menos de un segundo VeriDoc analiza el archivo en memoria para detectar manipulación o malware, valida las reglas fiscales de la DGI y cruza el texto contra el QR o el MRZ del reverso, bloqueando duplicados y dejando historial auditable sin guardar nunca los archivos ni datos personales sensibles."*

---

## 2. Tecnología

### 2.a. ¿Por qué eligieron este lenguaje y esta base de datos y no otros?
- **C# y ASP.NET Core (.NET 10):**
  1. **Precisión aritmética financiera nativa (`decimal` de 128 bits):** evita errores de punto flotante binario al validar `subtotal + itbms = total` y tasas de ITBMS (`0/7/10/15%`).
  2. **Alto rendimiento y seguridad integrada:** `RateLimiter` nativo, `CryptographicOperations.FixedTimeEquals`, `[GeneratedRegex]` con timeout anti-ReDoS, `BitOperations.PopCount` para distancia de Hamming en `pHash` y ecosistema de librerías puras .NET multiplataforma (`PdfPig`, `MetadataExtractor`, `ImageSharp`, `ZXing.Net`).
  3. **Tipado estático y pruebas rápidas:** 102 pruebas en xUnit ejecutándose en `558 ms`.
- **PostgreSQL 16 (alojado en Supabase):**
  1. **Integridad relacional ACID y tipos precisos:** claves foráneas `CASCADE`/`SET NULL`, índices compuestos sobre `(TipoHuella, ValorHash)`, `bigint` para `pHash` de 64 bits y `timestamptz`.
  2. **Listo para nube sin licencias costosas:** frente a SQL Server o bases NoSQL como MongoDB, PostgreSQL + Supabase nos brindó TLS obligatorio (`SSL Mode=Require`) y *connection pooling* (Supavisor puerto `6543`) desde el primer día.

### 2.b. ¿Qué arquitectura sigue el sistema y cómo se comunican sus capas o módulos?
Sigue una **Arquitectura Monolítica Modular en Capas** con **Tubería HTTP de Middlewares**, **Patrón Strategy** (`IDocumentValidator`) y **Puertos y Adaptadores** (`IMalwareScannerService`, `IDocumentFingerprintStore`, `IOcrExtractionProvider`, `IDgiVerificationClient`), totalmente desacoplada del cliente web modular `Veridoc.DemoClient/js/`.

Flujo unidireccional de comunicación:
1. `Veridoc.DemoClient` (o ERP externo) envía JSON (`POST /api/validations`) o `FormData` (`POST /api/validations/with-file`) vía HTTP/CORS + `X-Api-Key`.
2. **Middlewares:** `GlobalExceptionMiddleware` → `SecurityHeadersMiddleware` → `CORS` → `RateLimiter` → `ApiKeyAuthMiddleware` (apoyados en `Feedback/ApiErrorFactory`).
3. **Controlador delgado (`ValidationsController`):** delega inmediatamente a `ValidationService`.
4. **Capa Forense (`Forensics/`):** `MagicBytesValidator` → `IMalwareScannerService` → `PdfActiveContentInspector` / `ImageSharp` + `MetadataExtractor` + `pHash` en `MemoryStream`.
5. **Capa de Extracción y Cruce (`Extraction/`):** `LocalPdfTextExtractor` (PDF nativo), `QrAndMrzExtractorService` (`ZXing.Net` + `MrzTd1Parser` + `QrPayloadParser`) y `CrossCheckService`.
6. **Motor de Reglas (`Validators/`):** `CedulaIdentidadValidator` y `FacturaComercialValidator` vía `IDocumentValidator` + `FingerprintService` (`HMAC-SHA256`).
7. **Persistencia (`Data/` y `Models/`):** `VeridocDbContext` y `EfDocumentFingerprintStore` persisten en 6 tablas de Supabase PostgreSQL sobre TCP/SSL.

### 2.c. ¿Qué cambiarían de la tecnología si empezaran el proyecto hoy?
1. **Migraciones formales de EF Core (`dotnet ef migrations`)** en lugar de SQL idempotente en `DbInitializer.cs` para versionar cambios de esquema en producción.
2. **Autenticación multi-tenant con API Keys hasheadas en BD** desde el primer día (en vez de una sola clave en configuración).
3. **Contenerización versionada (`Dockerfile` + `docker-compose.yml` con `Veridoc.API` + `ClamAV`)** desde el inicio para levantar el escáner real en un solo comando.
4. **Política estricta de actualización de dependencias NuGet** (por ejemplo, mantener `SixLabors.ImageSharp` en la última versión parcheada para eliminar alertas `NU1902`/`NU1903`).

---

## 3. Alcance

### 3.a. ¿Qué hace el sistema hoy y qué quedó fuera?
**Implementado y verificado hoy (v2.0 — 102 pruebas PASS):**
- 5 endpoints REST documentados en Swagger UI (`GET /api/health`, `POST /api/validations`, `POST /api/validations/with-file`, `GET /api/validations/document-types`, `GET /api/validations/history`).
- 17 reglas de negocio panameñas (7 de cédula + 10 de factura, incluyendo normalización, RUC+DV DGI, ITBMS `0/7/10/15%`, CUFE, QR DGI y duplicidad `HMAC-SHA256`).
- Forense en RAM (`Magic Bytes`, `SHA-256`, `EXIF/XMP/PDF`, `pHash` Hamming ≤ 5, `RiskScore`/`Warnings`), escáner de malware (`EicarDemo`/`ClamAV`) e inspector de contenido activo PDF.
- Decodificación QR SFEP/cédula, parser MRZ TD1 (ICAO 9303), cruce anti-alteración con Levenshtein y extracción automática de facturas PDF nativas (`LocalPdfTextExtractor`).
- Puertos preparados (`IOcrExtractionProvider`, `IDgiVerificationClient`), módulo `Feedback/` centralizado e interfaz modular `Veridoc.DemoClient` con Drag & Drop y botón seguro al portal DGI.

**Fuera de alcance actual:**
- Inteligencia artificial / LLMs / RAG.
- Certificación legal estatal o aprobación automática de préstamos.
- Almacenamiento de archivos originales o PII en disco/nube.
- Scraping contra portales con CAPTCHA (se espera integración oficial PAC por `IDgiVerificationClient`).
- Portal multi-tenant con facturación comercial y microservicios distribuidos.

### 3.b. ¿Quiénes son los usuarios y qué puede hacer cada rol?
1. **Sistema Cliente / Integrador B2B:** Consume los endpoints JSON y multipart con `X-Api-Key`, recibe veredicto, `riskScore`, `forensics`, `extractedDocument`, `errors` y `warnings`, consulta catálogo e historial.
2. **Analista / Evaluador Operativo (`Veridoc.DemoClient`):** Arrastra facturas PDF/imagen o cédulas (anverso y reverso), usa ejemplos rápidos, obtiene autocompletado PDF, revisa el semáforo de riesgo, abre el enlace oficial de la DGI y consulta historial y reglas sin jerga técnica.
3. **Administrador Multi-Tenant (Proyección comercial):** Gestionará empresas cliente, rotación de API Keys, cuotas y reglas parametrizables.

### 3.c. ¿Qué restricciones (tiempo, conocimiento, recursos) definieron ese alcance?
- **Plazo académico acotado** con equipo universitario de 3 estudiantes.
- **Presupuesto cero en infraestructura** (usando capas gratuitas como Supabase Free, GitHub Actions y librerías Open-Source en .NET 10, por lo que OCR Cloud y PAC pago quedaron como puertos desacoplados listos para enchufar).
- **Marco legal (Ley 81 de 2019):** impuso diseñar todo con datos 100 % ficticios y procesamiento de archivos exclusivamente en RAM.

---

## 4. Deficiencias

### 4.a. ¿Cuál es la mayor debilidad técnica de su sistema hoy?
Identificamos **tres debilidades técnicas honestas y concretas**:
1. **Reglas compiladas en C# y falta de multi-tenancy:** modificar reglas o agregar nuevos tipos documentales requiere redespliegue, y la autenticación usa una sola `X-Api-Key` global sin aislamiento de historial ni huellas por empresa cliente (*tenant*).
2. **Dependencia de texto nativo o OCR externo para escaneos:** `LocalPdfTextExtractor` funciona excelente con PDFs digitales (CAFE), pero para fotografías o PDFs escaneados sin texto seleccionable se requiere conectar un proveedor real a `IOcrExtractionProvider` (como Azure Document Intelligence).
3. **Comparación lineal de `pHash` en memoria (`GetPerceptualHashBitsAsync`):** con pocos miles de registros es instantánea usando `BitOperations.PopCount`, pero con millones de documentos requeriría un índice especializado (ej. *BK-Tree* o extensión `pgvector`/LSH en PostgreSQL).

### 4.b. ¿Qué pasaría si 1,000 usuarios lo usaran al mismo tiempo?
1. **Bloqueo del `RateLimiter` en memoria (`Program.cs`):** el límite actual de `60 req/min` por IP en memoria rechazaría con `HTTP 429` a usuarios que compartan NAT corporativo, y no se sincroniza entre múltiples réplicas.
2. **Presión de RAM y CPU en `/api/validations/with-file`:** si 1,000 usuarios subieran simultáneamente archivos de `5–10 MB` en RAM, una sola instancia necesitaría varios gigabytes de memoria y saturaría CPU al decodificar imágenes (`ImageSharp`/`ZXing`/`PdfPig`).
3. **Cuello de botella en base de datos:** cada validación realiza consultas a `huellas_documentales` (incluyendo lectura de `pHash` previos) e inserciones en 4 tablas (`validaciones`, `detalles_error`, `reportes_forenses`, `huellas_documentales`), lo cual saturaría el plan gratuito de Supabase.

**Cómo escalarlo:** Rate limiting distribuido en **Redis**, escalado horizontal en **Azure Container Apps** con límites de concurrencia/cola para archivos pesados, caché en memoria para catálogo/`pHash` recientes y base de datos **Supabase Pro / Azure PostgreSQL Flexible** con *read replicas*.

### 4.c. ¿Qué vulnerabilidad de seguridad creen que tiene y cómo la corregirían?
Aunque ya implementamos defensas avanzadas (Magic Bytes, EICAR/ClamAV, `PdfActiveContentInspector`, límite de 64 MP, `FixedTimeEquals`, anti-Log Injection y anti-ReDoS), identificamos **cuatro brechas reales** en el código actual y su remediación:
1. **Alertas de seguridad conocidas en `SixLabors.ImageSharp 3.1.12` (`NU1902`/`NU1903`):** detectadas directamente al compilar en `Release`.
   - *Corrección:* actualizar el paquete a la versión parcheada más reciente y activar escaneo automático de dependencias (`dotnet list package --vulnerable`) en GitHub Actions.
2. **CORS con `AllowAnyOrigin()` (`Program.cs` línea 119):** necesario para abrir `DemoClient` localmente desde archivo, pero riesgoso en producción.
   - *Corrección:* sustituir por `WithOrigins(...)` estricta cargada desde variables de entorno.
3. **API Key única sin rotación ni aislamiento multi-tenant + clave de demo en `index.html`:** una filtración expondría el historial global (`GET /api/validations/history`).
   - *Corrección:* tabla `api_keys` con llaves hasheadas por `TenantId`, expiración, revocación y eliminación de cualquier clave precargada en frontend.
4. **Escáner de malware en modo `EicarDemo` por defecto y `FailClosed = false` (`appsettings.json`):** ideal para demostración local sin Docker, pero en producción debe ejecutarse `ClamAv` real con `FailClosed = true` para no aceptar archivos si el antivirus está caído.

---

## 5. Visión Futura

### 5.a. ¿Dónde ven este proyecto en uno o dos años?
En **1 a 2 años**, vemos a **VeriDoc** como una plataforma comercial **B2B API-as-a-Service** referente en Panamá y Centroamérica para validación documental antifraude: multi-tenant, con motor de reglas configurables por país, conector OCR Cloud activo (`IOcrExtractionProvider`), validación en vivo contra PACs autorizados (`IDgiVerificationClient`), clúster `ClamAV` y conectores directos para ERPs y fintechs.

### 5.b. ¿Qué funcionalidad agregarían primero y por qué?
1. **Multi-tenancy real (clientes, API Keys hasheadas, aislamiento de historial/huellas y cuotas):** indispensable para comercializar y cobrar suscripciones de forma segura.
2. **Conexión productiva de `IOcrExtractionProvider` (Azure Document Intelligence) y `ClamAv` en Docker:** cierra el ciclo para fotografías de cédulas y facturas escaneadas sin escritura manual.

### 5.c. ¿Lo ven como producto comercial, servicio institucional o proyecto académico? ¿Por qué?
Como **producto comercial B2B (SaaS / API-as-a-Service)**, porque ataca un dolor recurrente y medible en miles de PYMES, cooperativas, aseguradoras y fintechs (reducción de horas de revisión y prevención de fraude por alteración/duplicidad), con un bajo costo marginal por petición y un modelo claro de planes escalonados (Starter, Business, Enterprise).

---

## 6. Necesidades para Escalar

### 6.a. ¿Qué necesitarían para llevarlo a producción real (infraestructura, equipo, dinero)?
- **Infraestructura:** Contenedores Docker con autoescalado, `ClamAV` sidecar, PostgreSQL gestionado con respaldos diarios, Redis distribuido, WAF/TLS 1.3, Key Vault y observabilidad (OpenTelemetry).
- **Equipo inicial (4–5 roles):** 2 Backend (.NET/Seguridad/BD), 1 Frontend (Portal SaaS), 1 DevOps/QA y 1 Comercial/Producto B2B.
- **Capital semilla inicial (6–12 meses):** **\$15,000 a \$30,000 USD** cubriendo 12 meses de nube (~\$3,000–\$6,000), asesoría legal y cumplimiento Ley 81 (~\$3,000), pentesting externo (~\$3,500) y adquisición de primeros 20–50 clientes piloto.

### 6.b. ¿Migrarían a la nube? ¿A qué servicio y con qué costo aproximado?
Sí: la base de datos ya corre en **Supabase Cloud**, y desplegaríamos el cómputo en **Microsoft Azure** (integración nativa .NET 10) + **Cloudflare** en el perímetro.

| Componente Cloud | Fase Lanzamiento (Piloto) | Fase Crecimiento (1,000+ usuarios) |
| :--- | :---: | :---: |
| Azure Container Apps (`Veridoc.API` + `ClamAV`) | \$40 – \$70 / mes | \$180 – \$350 / mes |
| Supabase Pro / Azure PostgreSQL Flexible | \$25 – \$40 / mes | \$100 – \$200 / mes |
| Redis gestionado (Rate Limit + caché) | \$10 – \$20 / mes | \$55 – \$100 / mes |
| Cloudflare Pro (WAF) + Azure Key Vault | \$20 – \$25 / mes | \$25 – \$50 / mes |
| Observabilidad (Application Insights) + OCR por demanda | \$15 – \$35 / mes | \$90 – \$200 / mes |
| **Total Mensual Aproximado** | **\$110 – \$190 / mes** | **\$450 – \$900 / mes** |

### 6.c. ¿Qué alianzas o apoyo institucional les ayudarían a crecer? Especifique el porqué.
1. **SENACYT:** capital semilla no reembolsable para financiar la fase multi-tenant, certificaciones de ciberseguridad y pilotos sin dilución temprana.
2. **Centro de Innovación de Ciudad del Saber:** aceleración B2B SaaS, mentoría de precios/ventas corporativas y vinculación con inversionistas en Panamá.
3. **Proveedores Autorizados Calificados (PACs) y casas de ERP locales:** canal B2B2B multiplicador que permite activar `IDgiVerificationClient` y llegar a cientos de PYMES integrados en su software contable.
4. **Cámara de Comercio (CCIAP) y gremios cooperativos/fintech:** pilotos controlados para documentar ROI real (horas ahorradas y fraudes prevenidos).
5. **Incubadora Universitaria:** acompañamiento legal en propiedad intelectual, visibilidad en ferias tecnológicas y semillero de talento.

---

## 7. Preguntas Espontáneas (Verificación de Apropiación)

### 7.a. Muéstrenme en el código dónde ocurre `[función clave del sistema]`

| Función Clave que Puede Pedir el Jurado | Archivo Exacto | Clase / Método |
| :--- | :--- | :--- |
| **Endpoints JSON (`64 KB`) y Multipart (`10 MB`)** | `Veridoc.API/Controllers/ValidationsController.cs` | `ValidateDocument` y `ValidateDocumentWithFile` |
| **Normalización de cédula panameña** | `Veridoc.API/Validators/PanamanianCedulaNormalizer.cs` | `Normalize(...)` |
| **Algoritmo DGI Módulo 11 de RUC + DV** | `Veridoc.API/Validators/PanamaRucDvValidator.cs` | `TryCalculateDv(...)` y `ValidateDv(...)` |
| **ITBMS `0/7/10/15%`, CUFE (66 chars) y QR DGI** | `Veridoc.API/Validators/FacturaComercialValidator.cs` y `PanamaCufeValidator.cs` | `Validate(...)`, `IsValidCufe(...)`, `IsValidOfficialDgiQrUrl(...)` |
| **Duplicidad sin PII (`HMAC-SHA256`)** | `Veridoc.API/Services/FingerprintService.cs` y `ValidationService.cs` | `ComputeIdentityHmac`, `ComputeInvoiceCompositeHmac`, `BuildFingerprintCandidate` |
| **Magic Bytes + Forense en RAM + `pHash` Hamming** | `Veridoc.API/Forensics/MagicBytesValidator.cs` y `FileForensicsService.cs` | `TryDetectMimeType`, `AnalyzeSingleFileAsync`, `CheckPerceptualDuplicateAsync` |
| **Escáner de malware (`EicarDemo` / `ClamAV`)** | `Veridoc.API/Forensics/EicarDemoMalwareScannerService.cs` y `ClamAvMalwareScannerService.cs` | `ScanAsync(...)` |
| **Bloqueo de scripts y contenido activo en PDF** | `Veridoc.API/Forensics/PdfActiveContentInspector.cs` | `Inspect(PdfDocument)` |
| **Parser MRZ TD1 (4 dígitos de control ICAO)** | `Veridoc.API/Extraction/MrzTd1Parser.cs` | `TryParse(...)` y `ComputeCheckDigit(...)` |
| **Decodificación QR (`ZXing.Net`) y Cruce Anti-Alteración** | `Veridoc.API/Extraction/QrAndMrzExtractorService.cs` y `CrossCheckService.cs` | `ExtractAsync(...)`, `Evaluate(...)`, `LevenshteinDistance(...)` |
| **Extracción automática de facturas PDF nativas** | `Veridoc.API/Extraction/LocalPdfTextExtractor.cs` | `ExtractInvoiceFields(...)` |
| **Puertos desacoplados OCR Cloud y PAC/DGI** | `Veridoc.API/Extraction/IOcrExtractionProvider.cs` e `IDgiVerificationClient.cs` | Interfaces + implementaciones `Null*` |
| **Retroalimentación amigable y `HTTP 503` sin BD** | `Veridoc.API/Feedback/ApiErrorFactory.cs` y `FeedbackMessages.cs` | `Create(...)`, `WriteErrorAsync(...)`, `Get(...)` |
| **Pipeline de seguridad, Rate Limiting y DI** | `Veridoc.API/Program.cs`, `ApiKeyAuthMiddleware.cs`, `GlobalExceptionMiddleware.cs` | Configuración de Kestrel, `AddRateLimiter`, `FixedTimeEquals` |
| **Esquema idempotente de 6 tablas en Supabase** | `Veridoc.API/Data/DbInitializer.cs` y `PostgresConnectionStringHelper.cs` | `EnsurePublicSchemaSql`, `SeedCatalogAsync`, `Normalize` |
| **Cliente web modular, Drag & Drop y botón DGI** | `Veridoc.DemoClient/js/app.js`, `js/ui/upload.js`, `js/ui/results.js` | `sendValidation`, `assignFile`, `renderOutcome`, `getSafeOfficialDgiUrl` |

### 7.b. ¿Quién desarrolló este módulo? Explíquenme cómo funciona.
Cada integrante tiene aportes reales y trazables en ramas y Pull Requests de GitHub:
- **Brandom Arcia (Rama `Brandon` — PRs #3–#7, #9–#10):** Construyó la arquitectura base v1.0, el endurecimiento HTTP/seguridad, la integración Supabase/CI, el rediseño de la interfaz Drag & Drop, toda la **Fase 1 v2.0** (normalización de cédula, algoritmo DGI RUC+DV, ITBMS `0/7/10/15%`, CUFE/QR, `FingerprintService` `HMAC-SHA256` y `huellas_documentales`) y el pulido final de UI y documentación.
- **Luis (Rama `Luis` — PR #11):** Desarrolló toda la **Fase 2 v2.0** (`POST /api/validations/with-file` en RAM, `MagicBytesValidator`, `FileForensicsService` con `SHA-256`, `EXIF/XMP/PDF`, `pHash` Hamming ≤ 5 y `reportes_forenses`) y aportó dos controles de seguridad de alto nivel: el **escáner de malware en RAM (`EicarDemo`/`ClamAv`)** y el **inspector de contenido activo PDF (`PdfActiveContentInspector`)**, junto con `FileForensicsTests` y la guía de pruebas de seguridad de archivos.
- **Anthony (Rama `anthony_dev` — PRs #8, #12):** Actualizó la especificación v2.0, implementó la **Fase 3** (`MrzTd1Parser` ICAO 9303, `QrPayloadParser`, `QrAndMrzExtractorService` con `ZXing.Net`, `CrossCheckService` con Levenshtein) y la **Fase 4** (`LocalPdfTextExtractor`, puertos `IOcrExtractionProvider` e `IDgiVerificationClient`), además de diseñar el **sistema centralizado `Feedback/`**, modularizar el frontend en `Veridoc.DemoClient/js/` y escribir las suites `QrAndMrzExtractionTests`, `LocalPdfTextExtractorTests` y `FeedbackSystemTests`.

### 7.c. ¿Qué fue lo más difícil de construir y cómo lo resolvieron?
1. **Integración resiliente con Supabase y evolución de esquema sin pérdida de datos:** `EnsureCreatedAsync()` omitía tablas por los esquemas internos de Supabase (`auth`, `storage`) y Supavisor en puerto `6543` fallaba con sentencias preparadas; lo resolvimos con `PostgresConnectionStringHelper` (`MaxAutoPrepare = 0`, `SSL Mode=Require`) y DDL idempotente con `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` en `DbInitializer`.
2. **Analizar archivos potencialmente maliciosos 100 % en RAM sin romper la seguridad de los endpoints JSON:** aislamos `64 KB` en `POST /api/validations` frente a `10 MB` solo en `/with-file`, validando Magic Bytes, escáner de malware e inspección de contenido activo PDF *antes* de extraer texto o píxeles, y limitando dimensiones a `64 MP` contra bombas de descompresión.
3. **Evitar falsos positivos en forense y falsos negativos en cruces QR/MRZ:** separamos `Warnings` + `RiskScore` de `Errors` duros (ej. `iLovePDF` alerta `Medium` sin rechazar una factura válida), implementamos los 4 Check Digits ICAO 9303 en `MrzTd1Parser` y añadimos distancia de Levenshtein (≤ 1 carácter) con normalización sin tildes en `CrossCheckService`.

---

## 8. Cohesión del Equipo

### 8.a. ¿Cómo se distribuyeron el trabajo y por qué?
Trabajamos con **ramas independientes por integrante (`Brandon`, `Luis`, `anthony_dev`) y Pull Requests hacia `main`** divididos en 4 fases secuenciales y desacopladas por interfaces:
- **Brandon** estableció los contratos base, seguridad HTTP, Supabase y la **Fase 1** (`IFingerprintService` / `IDocumentFingerprintStore`) para que Luis pudiera reutilizar el almacén de huellas sin conflictos.
- **Luis** construyó la **Fase 2** (`Forensics/` + `ValidatedFileBuffer` + malware/PDF activo) exponiendo buffers seguros en memoria listos para la capa de extracción.
- **Anthony** consumió esos buffers seguros en las **Fases 3 y 4** (`Extraction/`), cerró la experiencia de usuario con `Feedback/` y modularizó el cliente JS.

### 8.b. ¿Qué aprendió cada uno con este proyecto?
- **Brandom Arcia:** Arquitectura API-first en .NET 10, endurecimiento HTTP, integración cloud con Supabase/Supavisor, algoritmos fiscales panameños (RUC+DV DGI, CUFE), criptografía defensiva (`HMAC-SHA256`, `FixedTimeEquals`) y coordinación de flujos Git/CI.
- **Luis:** Ciberseguridad aplicada a archivos binarios en memoria (`Magic Bytes`, protocolos TCP `INSTREAM` de `ClamAV`, firma EICAR, diccionarios internos de PDF con `PdfPig`, metadatos `EXIF/XMP` y hashing perceptual `pHash` con distancia de Hamming).
- **Anthony:** Estándares internacionales de identidad (`ICAO 9303 MRZ TD1`), decodificación QR sobre imágenes y PDFs (`ZXing.Net`), algoritmos de comparación difusa (Levenshtein), diseño de arquitectura extensible por puertos/adaptadores y diseño UX de retroalimentación libre de jerga técnica.

### 8.c. Si un integrante faltara mañana, ¿podría otro mantener su parte?
**Sí, sin fricción.** El repositorio garantiza continuidad total mediante:
1. **Separación estricta por carpetas e interfaces** (`Controllers`, `Middlewares`, `Feedback`, `Services`, `Forensics`, `Extraction`, `Validators`, `Data`, `Models` y `Veridoc.DemoClient/js/`).
2. **Guías internas vivas** en `documents/` (incluyendo `Veridoc_Reglas_Codigo_y_Feedback.md` y `Veridoc_Guia_Pruebas_Seguridad_Archivos.md`) y comentarios XML en español en todo el código.
3. **Red de seguridad de 102 pruebas automatizadas en xUnit + GitHub Actions CI (`dotnet-ci.yml`)**, que detecta cualquier regresión en menos de un segundo antes de hacer merge a `main`.
