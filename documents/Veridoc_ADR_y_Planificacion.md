# Veridoc API — Decisiones de Arquitectura (ADR), Planificación por Fases y Riesgos (v2.0)

Este documento registra formalmente las decisiones arquitectónicas del MVP v1.0 (**ADR-001 a ADR-006**) y las nuevas decisiones aprobadas para la evolución **VeriDoc v2.0** (**ADR-007 a ADR-010**), junto con el plan de construcción por fases y la matriz de riesgos actualizada.

---

## 1. Registro de Decisiones de Arquitectura (ADR)

### Base Implementada (MVP v1.0)

#### ADR-001: Arquitectura Monolítica Modular en ASP.NET Core (.NET 10)
- **Estado:** Implementado (v1.0).
- **Decisión:** Mantener un único servicio backend (`Veridoc.API`) organizado por módulos internos (`Controllers`, `Services`, `Validators`, `Forensics`, `Extraction`, `Data`, `Models`, `DTOs`, `Middlewares`), evitando complejidad innecesaria de microservicios o colas.
- **Consecuencias:** Depuración simple desde Visual Studio, despliegues atómicos y latencias de validación JSON inferiores a $25\text{ ms}$.

#### ADR-002: Recepción Polimórfica con `JsonElement` y Patrón Strategy (`IDocumentValidator`)
- **Estado:** Implementado (v1.0).
- **Decisión:** Recibir el nodo `Document` como `JsonElement?` y resolver dinámicamente los validadores (`CedulaIdentidadValidator`, `FacturaComercialValidator`) mediante inyección de `IEnumerable<IDocumentValidator>`.
- **Consecuencias:** Agregar nuevas reglas o tipos documentales no modifica el controlador ni rompe contratos existentes.

#### ADR-003: Modelo Híbrido de Reglas (Lógica en C# + Catálogo en PostgreSQL/Supabase)
- **Estado:** Implementado (v1.0).
- **Decisión:** Programar la lógica determinista en clases C# compiladas (`[GeneratedRegex]` y aritmética `decimal`) y sincronizar automáticamente al arranque (`DbInitializer`) el catálogo en `tipos_documento` y `reglas_validacion` de Supabase.
- **Consecuencias:** Permite pruebas unitarias rápidas en xUnit con trazabilidad relacional en PostgreSQL.

#### ADR-004: Minimización de Datos Personales y Procesamiento Sin Persistencia Binaria (Ley 81 de 2019)
- **Estado:** Implementado (v1.0) y Extendido para v2.0.
- **Decisión:** No almacenar jamás el JSON original del documento, valores personales en claro ni archivos PDF/imágenes subidos en disco o base de datos. En v2.0, todo archivo recibido en `POST /api/validations/with-file` se procesa exclusivamente en RAM (`MemoryStream`) y se descarta al concluir la petición; en PostgreSQL solo se persisten metadatos técnicos, resultados de reglas y huellas irreversibles (`HMAC-SHA256`, `SHA-256`, `pHash`).
- **Consecuencias:** Cumplimiento estricto del principio de minimización de datos (Ley 81 de 2019 de Panamá) incluso al incorporar capacidades antifraude y forenses.

#### ADR-005: Autenticación mediante `X-Api-Key` en Tiempo Constante
- **Estado:** Implementado (v1.0).
- **Decisión:** Exigir la cabecera `X-Api-Key` validada mediante `CryptographicOperations.FixedTimeEquals`, manteniendo secretos en `appsettings.Development.json` (excluido en `.gitignore`) o variables de entorno.

#### ADR-006: Cliente de Demostración Externo y Desacoplado (`Veridoc.DemoClient`)
- **Estado:** Implementado (v1.0) y Extendido para v2.0.
- **Decisión:** Conservar `Veridoc.DemoClient` (HTML5 + CSS3 + JS/Fetch) como cliente web externo independiente sin lógica de negocio, incorporando una pestaña de **Carga de Archivos (Drag & Drop)** para PDFs e imágenes (con doble ranura Anverso/Reverso en Cédula) y un panel visual de diagnóstico forense y cruce QR/MRZ.

---

### Nuevas Decisiones Aprobadas (Evolución v2.0)

#### ADR-007: Endpoints Duales con Límites de Carga Aislados (`64 KB` JSON vs `10 MB` Archivo)
- **Estado:** Aprobado para Fase 2.
- **Contexto:** `Veridoc.API` endureció Kestrel a `64 KB` para proteger los endpoints JSON contra ataques DoS, pero una factura PDF o fotografía de cédula pesa entre `200 KB` y `8 MB`.
- **Decisión:** Mantener `POST /api/validations` restringido a `64 KB` (`application/json`) y crear un endpoint separado `POST /api/validations/with-file` (`multipart/form-data`) con límite explícito de `10 MB`, validación obligatoria de **Magic Bytes** (`%PDF-`, JPEG, PNG) y lectura en memoria acotada.
- **Consecuencias:** Preserva intacta la seguridad y compatibilidad de v1.0 mientras habilita inspección forense de archivos de forma segura.

#### ADR-008: Capa Forense de Integridad con Severidades (`Errors` vs `Warnings` + `RiskScore`)
- **Estado:** Aprobado para Fase 2.
- **Contexto:** Evaluar metadatos `EXIF/XMP/PDF` (`Creator`/`Producer`) detecta herramientas como `Adobe Photoshop`, `Canva`, `CorelDRAW` o `iLovePDF`, pero muchos contribuyentes legítimos comprimen facturas válidas con `iLovePDF` o diseñan formatos en `Canva`. Un rechazo duro automático generaría falsos positivos.
- **Decisión:**
  1. Usar librerías puras .NET multiplataforma: `MetadataExtractor` (EXIF/XMP), `UglyToad.PdfPig` (metadatos y estructura PDF), `SixLabors.ImageSharp` + `CoenM.ImageSharp.ImageHash` (`pHash` de 64 bits con distancia de Hamming $\le 5$) y `SHA256` nativo.
  2. Separar **Errores Duros (`Errors`)** (que marcan `isValid = false`, como duplicidad exacta, aritmética inválida o discrepancia QR/MRZ) de **Alertas Forenses (`Warnings`)** que incrementan `riskScore` (`0–100`) y `riskLevel` (`Low`/`Medium`/`High`) para revisión manual.
- **Consecuencias:** Reduce drásticamente falsos positivos en operación real sin perder visibilidad antifraude.

#### ADR-009: Control de Duplicidad Mediante Huellas `HMAC-SHA256` Normalizadas
- **Estado:** Aprobado para Fase 1.
- **Contexto:** Se requiere detectar cédulas repetidas (aun con ceros a la izquierda: `08-0800-00123` vs `8-800-123`) y facturas duplicadas (subidas primero como PDF y luego escaneadas) sin almacenar PII en PostgreSQL.
- **Decisión:**
  1. Normalizar la cédula removiendo ceros a la izquierda por segmento antes de validar y hashear (`HMAC-SHA256`).
  2. Construir llave compuesta para facturas (`rucNormalizado|numeroFactura|fechaEmision|total:F2`) y persistir únicamente su `HMAC-SHA256` en la tabla `huellas_documentales`.
  3. Mantener una clave secreta de HMAC (`Security:FingerprintHmacKey`) en configuración fuera del repositorio Git para impedir ataques de diccionario/rainbow tables sobre cédulas panameñas.
- **Consecuencias:** Detección instantánea de duplicados con privacidad criptográfica alineada a la Ley 81 de 2019.

#### ADR-010: Validación Fiscal Panameña (SFEP/DGI) y Decodificación Local QR/MRZ
- **Estado:** Aprobado para Fases 1 y 3.
- **Contexto:** En Panamá rige el Sistema de Facturación Electrónica (SFEP) con tasas de ITBMS (`0%`, `7%`, `10%`, `15%`), algoritmo oficial módulo 11 de RUC+DV y códigos CUFE/QR hacia `dgi-fep.mef.gob.pa`; mientras que la cédula panameña moderna cuenta con QR y zona MRZ en el reverso.
- **Decisión:**
  1. Implementar de forma 100 % local y determinista: algoritmo RUC+DV de la DGI, tasas ITBMS `0/7/10/15%`, validación estructural de CUFE (`FE...`, 66 chars) y decodificación de QR (`ZXing.Net.Bindings.ImageSharp.V3`) y MRZ TD1 (ICAO 9303 con verificación de dígitos de control).
  2. Cruzar los datos decodificados contra los campos enviados para detectar alteración visual del plástico o del PDF.
  3. Definir puertos desacoplados (`IOcrExtractionProvider`, `IDgiVerificationClient`) para incorporar OCR en nube o consulta oficial vía PAC en Fase 4 sin acoplar el núcleo.
- **Consecuencias:** Máxima precisión sin depender de APIs externas de pago ni exponerse a bloqueos por CAPTCHA.

---

## 2. Plan de Construcción por Fases

### Hito Completado — MVP v1.0 (Semanas 1 a 4)
- **Estado:** Completado y verificado (`41/41` pruebas en xUnit + CI en GitHub Actions + persistencia en Supabase + `Veridoc.DemoClient` v1.0).

---

### Hoja de Ruta de Implementación — VeriDoc v2.0

| Fase | Nombre | Alcance Técnico Detallado | Entregable / Criterio de Aceptación |
| :---: | :--- | :--- | :--- |
| **Fase 1** | **Reglas Fiscales PA y Duplicidad HMAC (JSON)** | • Normalización de cédula (`08-0800-00123 → 8-800-123`).<br>• Algoritmo oficial DGI de **RUC + DV**.<br>• ITBMS ampliado a **`0%`, `7%`, `10%`, `15%`**.<br>• Validación estructural de **CUFE** y dominio oficial QR DGI.<br>• Tabla `huellas_documentales` + control de duplicidad `HMAC-SHA256` (identidad y llave compuesta de factura). | `POST /api/validations` soporta todas las reglas nuevas sin romper v1.0; suite crece a **~60 pruebas en verde**. |
| **Fase 2** | **Capa Forense de Archivos + Nueva UI Drag & Drop** | • Nuevo endpoint `POST /api/validations/with-file` (`<= 10 MB`, en RAM).<br>• Magic Bytes + `SHA-256` (duplicado exacto) + `MetadataExtractor`/`PdfPig` (EXIF/XMP/PDF) + `pHash` con distancia de Hamming.<br>• Tablas `reportes_forenses` y columnas `NivelRiesgo`/`PuntajeRiesgo`/`Severidad`.<br>• Nueva pestaña de **Carga de Archivos (Drag & Drop + Anverso/Reverso)** y **Panel Forense** en `Veridoc.DemoClient`. | Un usuario sube un PDF o imagen desde el navegador, visualiza `RiskScore`, alertas de software de edición y bloqueo por archivo duplicado exacto o visual. |
| **Fase 3** | **Decodificación QR / MRZ y Cruce Anti-Alteración** | • Integración de `ZXing.Net.Bindings.ImageSharp.V3` para decodificar QR de Factura SFEP y reverso de Cédula.<br>• Parser **MRZ TD1 (ICAO 9303)** con validación matemática de dígitos de control.<br>• Motor de cruce (`CrossCheckService`): compara datos del reverso/QR contra datos declarados (`IDENTITY_CROSSCHECK_MISMATCH`, `QR_DATA_MISMATCH`). | La API detecta automáticamente si el texto declarado de una cédula o factura no coincide con su QR/MRZ. |
| **Fase 4** | **Extracción Automática (PDF Nativo / OCR) y Puertos Externos** | • Implementación de `LocalPdfTextExtractor` (`PdfPig`) para extraer campos automáticamente de facturas SFEP digitales.<br>• Interfaz `IOcrExtractionProvider` lista para conectar OCR Cloud (Azure Document Intelligence / Textract) en escaneos complejos.<br>• Interfaz `IDgiVerificationClient` para consulta futura de CUFE vía PAC autorizado. | Subir una factura electrónica PDF nativa permite autocompletar y validar sus campos sin captura manual. |

---

## 3. Matriz de Gestión de Riesgos (v1.0 + v2.0)

| Riesgo Identificado | Impacto | Mitigación Implementada / Planificada | Estado |
| :--- | :---: | :--- | :---: |
| **Falsos positivos en metadatos (`iLovePDF`, `Canva`)** | Alto | Clasificación por severidad (`Warning` + `RiskScore`) en vez de rechazo duro automático; lista configurable de software sospechoso por tipo documental (ADR-008). | Planificado (Fase 2) |
| **Subida de archivos maliciosos o bombas de compresión (DoS)** | Crítico | Límite estricto `<= 10 MB` solo en `/with-file`, validación de Magic Bytes reales antes de parsear, límites de dimensiones de imagen en `ImageSharp` y procesamiento sin ejecución ni escritura en disco (ADR-007). | Planificado (Fase 2) |
| **Exposición de PII o incumplimiento de Ley 81 al detectar duplicados** | Crítico | Prohibición total de guardar archivos o campos personales en claro; uso exclusivo de `HMAC-SHA256` con clave secreta de servidor y `MemoryStream` descartable (ADR-004 y ADR-009). | Activo (v1.0) / Ampliado (v2.0) |
| **Colisiones o falsos positivos en `pHash` en plantillas de factura similares** | Medio | Ajuste de umbral de distancia de Hamming ($\le 5$ bits) y combinación de `pHash` con alerta forense o llave compuesta HMAC antes de bloqueo duro. | Planificado (Fase 2) |
| **Variaciones en formato de QR trasero de cédula o calidad de fotos** | Medio | Soporte dual QR + MRZ TD1 con degradación limpia (`qrDecoded: false` como advertencia informativa cuando la imagen esté borrosa, sin lanzar HTTP 500). | Planificado (Fase 3) |
| **Cálculo erróneo de DV de RUC en casos especiales de la DGI** | Alto | Batería dedicada de pruebas unitarias cubriendo Persona Natural, Jurídica (Folio/Tomo/Asiento), `NT`, `PE`, `E`, `N`, `AV` y `PI` según especificación DGI. | Planificado (Fase 1) |
| **Errores de redondeo o regresiones entre fases** | Alto | Aritmética `decimal` con `MidpointRounding.AwayFromZero`, compatibilidad retroactiva de `/api/validations` y ejecución continua en GitHub Actions (`dotnet-ci.yml`). | Activo |
