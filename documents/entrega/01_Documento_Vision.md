# Documento Visión — VeriDoc API (v2.0)

| Campo | Detalle |
| :--- | :--- |
| **Proyecto** | VeriDoc API — Plataforma RESTful de Validación Documental, Forense en RAM y Antifraude |
| **Versión del Documento** | 2.0 (Entrega Final v2.0) |
| **Institución** | `[Nombre de la Universidad]` |
| **Facultad / Carrera** | `[Facultad / Carrera]` |
| **Asignatura** | `[Nombre de la Asignatura]` |
| **Docente / Asesor** | `[Nombre del Profesor / Asesor]` |
| **Equipo de Desarrollo** | Brandom Arcia, Luis `[Apellido]`, Anthony `[Apellido]` |
| **Fecha de Entrega** | `[DD/MM/AAAA]` |

---

## 1. Introducción

### 1.1 Propósito
El presente **Documento Visión** define el alcance estratégico, la problemática de negocio, la propuesta de valor, los perfiles de usuarios, las capacidades implementadas en **VeriDoc v2.0** y su proyección comercial B2B. Sirve como guía ejecutiva y técnica para los evaluadores académicos, el equipo de desarrollo y potenciales clientes o aliados estratégicos.

### 1.2 Alcance del Producto (v2.0 Implementado)
**VeriDoc API** es un servicio backend RESTful desarrollado en **C# (.NET 10)**, **ASP.NET Core Web API** y **PostgreSQL 16 (Supabase)**, diseñado para automatizar la verificación de integridad, cumplimiento fiscal/identitario panameño, análisis forense de archivos y detección antifraude sobre documentos estructurados (JSON) y archivos adjuntos (PDF, JPG y PNG).

En su versión **v2.0**, el producto entrega:
- **Motor determinista ampliado (17 reglas de negocio):**
  - **Cédula de Identidad (`cedula_identidad`, 7 reglas):** normalización de ceros a la izquierda, nomenclatura panameña oficial, soporte de `nombreCompleto` o `nombres`/`apellidos`, mayoría de edad (≥ 18 años), coherencia cronológica, vigencia y control de duplicidad `HMAC-SHA256`.
  - **Factura Comercial SFEP/DGI (`factura_comercial`, 10 reglas):** algoritmo oficial DGI Módulo 11 de **RUC + Dígito Verificador (DV)**, tasas vigentes de **ITBMS (`0%`, `7%`, `10%`, `15%`)**, consistencia aritmética exacta al centavo, estructura **CUFE** (66 caracteres `FE...`), validación de dominio oficial QR DGI (`dgi-fep.mef.gob.pa`) y duplicidad compuesta `HMAC-SHA256`.
- **Capa Forense y de Seguridad de Archivos 100 % en Memoria RAM (`POST /api/validations/with-file`):** validación de *Magic Bytes*, escaneo de malware en RAM (`EicarDemo` / cliente TCP `ClamAV`), inspección de contenido activo PDF (bloqueo de `/JavaScript`, `/Launch`, `/OpenAction`, `/EmbeddedFile`), huella `SHA-256` (duplicado exacto), `pHash` de 64 bits con distancia de Hamming ≤ 5 (duplicado visual), metadatos `EXIF/XMP/PDF` y semáforo `RiskScore` (`0–100`) diferenciando `Errors` de `Warnings`.
- **Decodificación QR/MRZ, Cruce Anti-Alteración y Extracción PDF Nativa:** decodificación de QR SFEP y reverso de cédula (`ZXing.Net`), parser **MRZ TD1 (ICAO 9303)** con 4 dígitos verificadores matemáticos, cruce de consistencia (`CrossCheckService` con distancia de Levenshtein) y extracción automática de facturas PDF digitales (`LocalPdfTextExtractor` con `PdfPig`) más puertos desacoplados para OCR Cloud y PAC autorizado.
- **Privacidad por diseño (Ley 81 de 2019 de Panamá):** los archivos se procesan exclusivamente en `MemoryStream` y nunca se guardan en disco ni en base de datos; PostgreSQL almacena únicamente metadatos de auditoría y huellas irreversibles (`HMAC-SHA256`, `SHA-256`, `pHash`).
- **Interfaz Web Profesional y Desacoplada (`Veridoc.DemoClient`):** diseño fintech en JavaScript modular con carga **Drag & Drop** (Factura PDF/Imagen y Anverso/Reverso de Cédula), autocompletado PDF, botón seguro al portal DGI y sistema centralizado de retroalimentación amigable.

### 1.3 Guardarraíl Funcional (Límites de Responsabilidad)
> **Nota importante:** VeriDoc API verifica exclusivamente condiciones técnicas, matemáticas, estructurales y forenses expresadas en sus reglas implementadas. **No** certifica autenticidad legal ante el Tribunal Electoral ni la DGI, **no** reemplaza validaciones oficiales del Estado y **no** toma decisiones automáticas de aprobación crediticia, comercial o financiera.

---

## 2. Posicionamiento

### 2.1 Declaración del Problema

| Elemento | Descripción |
| :--- | :--- |
| **El problema de** | Revisión manual, lenta y vulnerable a alteraciones visuales de documentos administrativos y financieros (cédulas de identidad y facturas electrónicas/comerciales), sumada a la dificultad de detectar documentos editados, duplicados o con datos incongruentes. |
| **Afecta a** | PYMES, departamentos contables y administrativos, cooperativas, financieras, fintechs y oficiales de cumplimiento o crédito en Panamá. |
| **Cuyo impacto es** | Retrasos operativos, pagos o registros duplicados, errores de ITBMS/RUC, exposición a PDFs alterados o con contenido malicioso y ausencia de trazabilidad auditable conforme a la Ley 81 de 2019. |
| **Una solución exitosa sería** | Una API REST desacoplada y segura que combine reglas fiscales/identitarias deterministas, análisis forense y escaneo de archivos 100 % en memoria RAM, cruce QR/MRZ/CUFE y control de duplicidad por huellas criptográficas sin almacenar datos personales ni archivos. |

### 2.2 Declaración de Posicionamiento del Producto

| Dimensión | Posicionamiento de VeriDoc API v2.0 |
| :--- | :--- |
| **Para** | Empresas, PYMES, fintechs, cooperativas y equipos de desarrollo en Panamá y Latinoamérica. |
| **Quienes** | Necesitan verificar integridad, coherencia fiscal/identitaria y señales de manipulación documental antes de procesar trámites, créditos o contabilizaciones. |
| **VeriDoc API** | Es una plataforma backend B2B (*API-as-a-Service*) de validación documental determinista y forense en memoria. |
| **Que** | Valida JSON y archivos PDF/JPG/PNG en milisegundos, cruza datos visibles contra QR/MRZ/CUFE, bloquea archivos maliciosos o duplicados y calcula un puntaje de riesgo (`0–100`) cumpliendo minimización de datos (Ley 81 de 2019). |
| **A diferencia de** | Revisiones manuales propensas a error, hojas de cálculo sin trazabilidad o plataformas de IA costosas y no deterministas para controles básicos y fiscales. |
| **Nuestro producto** | Entrega diagnósticos 100 % deterministas, auditables, económicos de operar, sin persistencia de documentos sensibles y listos para integrarse vía REST/OpenAPI en cualquier ERP o app. |

---

## 3. Interesados (Stakeholders) y Perfiles de Usuarios

| Perfil / Stakeholder | Interés Principal y Capacidades |
| :--- | :--- |
| **Sistema Cliente / Desarrollador Integrador** | Integra `POST /api/validations` (JSON) o `POST /api/validations/with-file` (`multipart/form-data`) usando `X-Api-Key`, consulta catálogo de reglas y audita historial vía REST/Swagger. |
| **Analista / Evaluador Operativo (`Veridoc.DemoClient`)** | Arrastra PDFs o imágenes (anverso y reverso), recibe autocompletado de facturas PDF, visualiza el semáforo de riesgo, alertas forenses, botón de verificación DGI e historial sin conocimientos técnicos. |
| **Oficiales de Cumplimiento y Auditoría** | Obtienen trazabilidad completa (`CorrelationId`, nivel de riesgo, reportes forenses, huellas anti-duplicado) con garantía verificable de cero almacenamiento de PII ni archivos originales. |
| **Administrador Multi-Tenant (Proyección Post-v2.0)** | *Roadmap comercial:* gestionará cuentas cliente (*tenants*), emisión/rotación de API Keys hasheadas, cuotas de consumo y reglas parametrizables. |

---

## 4. Capacidades Implementadas (v2.0) vs. Proyección Comercial

| Capacidad | Beneficio | Estado |
| :--- | :--- | :---: |
| Reglas fiscales PA (RUC+DV DGI, ITBMS `0/7/10/15%`, CUFE, QR DGI) y normalización de cédula | Precisión legal y contable adaptada a Panamá sin dependencias externas. | **Implementado (Fase 1)** |
| Control anti-duplicado `HMAC-SHA256` sin PII (`huellas_documentales`) | Bloquea cédulas repetidas (aun con ceros líderes) y facturas duplicadas cumpliendo Ley 81. | **Implementado (Fase 1)** |
| Capa forense en RAM (`MagicBytes`, `SHA-256`, `EXIF/XMP/PDF`, `pHash` Hamming ≤ 5, `RiskScore`) | Detecta archivos manipulados o visualmente duplicados reduciendo falsos positivos (`Warnings` vs `Errors`). | **Implementado (Fase 2)** |
| Escáner de malware en RAM (`EicarDemo` / `ClamAV`) e inspector de contenido activo PDF | Bloquea amenazas antes de invocar parsers PDF/imagen (`/JavaScript`, `/Launch`, `/OpenAction`, EICAR). | **Implementado (Fase 2+)** |
| Decodificación QR/MRZ TD1 (ICAO 9303) y cruce anti-alteración (`CrossCheckService`) | Detecta si el texto visible del documento fue alterado respecto al QR SFEP o reverso de la cédula. | **Implementado (Fase 3)** |
| Extracción automática de facturas PDF nativas (`LocalPdfTextExtractor`) y puertos OCR/DGI | Elimina captura manual en PDFs digitales y deja arquitectura lista para OCR Cloud y PAC autorizado. | **Implementado (Fase 4)** |
| Sistema centralizado de retroalimentación (`Feedback/`) e interfaz modular fintech | Mensajes claros para usuarios finales, manejo offline/timeout y detalles técnicos aislados. | **Implementado (v2.0)** |
| Gestión multi-tenant de clientes, portal SaaS, facturación y conectores OCR/PAC en nube | Habilita comercialización B2B masiva con cuotas y SLA por empresa. | **Roadmap Comercial** |

---

## 5. Objetivos de Calidad Alcanzados

1. **Cobertura documental y antifraude:** 2 tipos documentales panameños con **17 reglas de negocio** + análisis forense completo, escaneo de malware/PDF activo y decodificación QR/MRZ.
2. **Verificación automatizada:** **102 / 102 pruebas automatizadas en xUnit PASS (100 %)** ejecutadas en `558 ms` en modo `Release`, integradas en GitHub Actions CI.
3. **Privacidad verificable:** 6 tablas en PostgreSQL (Supabase) con **0 % de datos personales en claro y 0 archivos persistidos en disco o BD**.

---

## 6. Visión Futura, Modelo Comercial y Alianzas (12 a 24 Meses)

### 6.1 Modelo Comercial B2B (API-as-a-Service)
- **Plan Starter (PYMES y despachos contables):** Validación mensual de facturas SFEP, control de duplicidad y detección forense básica.
- **Plan Business (Fintechs, cooperativas y financieras):** Multi-tenant, alto volumen, webhooks, catálogo ampliado (pasaportes, fichas CSS, constancias salariales) y conector OCR Cloud vía `IOcrExtractionProvider`.
- **Plan Enterprise (Banca y aseguradoras):** Despliegue dedicado/nube privada, consulta oficial PAC vía `IDgiVerificationClient`, integración `ClamAV` en clúster y auditoría avanzada.

### 6.2 Alianzas Estratégicas en Panamá
- **SENACYT:** Fondos de capital semilla e innovación empresarial para escalar la fase multi-tenant y certificaciones de seguridad.
- **Centro de Innovación de Ciudad del Saber:** Aceleración B2B SaaS, mentoría comercial y acceso a redes de inversión.
- **Proveedores Autorizados Calificados (PACs) y desarrolladores de ERP/Contabilidad locales:** Integración directa como capa de pre-validación antifraude antes de contabilizar o aprobar pagos.
- **Cámara de Comercio (CCIAP) y gremios cooperativos/fintech:** Pilotos medibles en empresas reales para cuantificar ahorro de horas-hombre y reducción de fraude documental.
- **Incubadora Universitaria:** Acompañamiento legal, propiedad intelectual y validación temprana.
