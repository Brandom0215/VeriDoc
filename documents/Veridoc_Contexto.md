# Veridoc API

## Contexto General del Proyecto, Alcance v2.0 y Guía de Desarrollo

**Documento para:** Equipo de Desarrollo y Antigravity\
**Versión:** 2.0 (Evolución sobre MVP v1.0)\
**Estado:** MVP v1.0 Implementado y Verificado | Extensión v2.0 (Antifraude, Forense de Archivos, QR/MRZ e Interfaz de Carga) Aprobada para Implementación por Fases\
**Stack principal:** C# (.NET 10), ASP.NET Core Web API, Entity Framework Core, PostgreSQL (Supabase) y Cliente Web Ligero (HTML5 + CSS3 + JS/Fetch)

---

## 1. Propósito de este Documento

Este documento consolida la visión funcional, las decisiones técnicas confirmadas y el alcance actualizado de **Veridoc API** para guiar la evolución desde el MVP v1.0 hacia la versión **v2.0** con validación documental panameña avanzada, **Capa Forense de Integridad de Archivos** y **nueva interfaz de carga de documentos (PDF e imágenes)**.

Al leer o modificar código del repositorio, distingue siempre entre:
- **Implementado (v1.0):** ya existe en el código fuente y está cubierto por las 41 pruebas automatizadas actuales.
- **Aprobado para v2.0 (en construcción por fases):** forma parte oficial de la nueva arquitectura y se construirá incrementalmente de Fase 1 a Fase 4.
- **Fuera de alcance actual:** no debe incorporarse sin aprobación expresa del equipo.

---

## 2. Resumen del Proyecto y Propuesta de Valor

**Veridoc API** es un servicio backend RESTful en **C# (.NET 10)** y **PostgreSQL** que valida documentos estructurados y archivos adjuntos (PDF e imágenes) mediante un motor determinista de reglas de negocio, controles fiscales/identitarios de Panamá y análisis forense de integridad.

La solución se compone de dos piezas desacopladas:
1. **`Veridoc.API`:** Núcleo RESTful que concentra toda la lógica de negocio, análisis forense de archivos en memoria, decodificación QR/MRZ, detección de duplicados sin exponer datos personales y auditoría en PostgreSQL/Supabase.
2. **`Veridoc.DemoClient`:** Interfaz web independiente y ligera (HTML5 + CSS3 + JS/Fetch) que permite probar tanto el envío JSON tradicional como la **nueva carga de archivos (PDF / imágenes con Drag & Drop y doble cara para cédula)**, visualizando el veredicto, errores por campo, alertas forenses, puntaje de riesgo e historial.

### Guardarraíl Funcional
Veridoc comprueba únicamente las condiciones técnicas, matemáticas, estructurales y forenses expresadas en sus reglas implementadas. **No certifica autenticidad legal ante el Estado, no reemplaza la validación oficial del Tribunal Electoral ni de la DGI, y no toma decisiones financieras ni aprueba créditos.**

---

## 3. Alcance del Proyecto (v1.0 + Evolución v2.0)

### 3.1. Base Implementada (MVP v1.0)
- API REST en ASP.NET Core (.NET 10) con arquitectura monolítica modular y patrón **Strategy** (`IDocumentValidator`).
- Endpoints operativos: `GET /api/health`, `POST /api/validations`, `GET /api/validations/document-types`, `GET /api/validations/history`.
- Validación JSON de `cedula_identidad` (6 reglas) y `factura_comercial` (6 reglas).
- Seguridad endurecida: `X-Api-Key` con comparación en tiempo constante, Rate Limiting (`60 req/min` por IP), cabeceras defensivas, `X-Correlation-Id` sanitizado, límite de `64 KB` y `MaxDepth = 16` en JSON.
- Persistencia en PostgreSQL/Supabase (`tipos_documento`, `reglas_validacion`, `validaciones`, `detalles_error`) bajo **minimización de datos (Ley 81 de 2019)**.
- Cliente web `Veridoc.DemoClient` con formulario dinámico, editor JSON y presets de prueba.
- Suite de 41 pruebas automatizadas en xUnit y CI en GitHub Actions.

### 3.2. Nuevas Integraciones Aprobadas (VeriDoc v2.0)

#### A. Capa 1 — Integridad Forense de Archivos (PDF e Imágenes)
Antes de aceptar un archivo adjunto, el backend ejecuta el análisis forense **100 % en memoria (`Stream` / RAM)** sin guardar nunca el binario en disco:
1. **Validación de Magic Bytes y límites:** Verifica la firma binaria real (PDF `%PDF-`, JPEG `FF D8 FF`, PNG `89 50 4E 47`) y aplica límite dedicado (`<= 10 MB`) aislado del límite JSON de `64 KB`.
2. **Hash criptográfico (`SHA-256`):** Calcula la huella exacta del archivo. Si el hash ya existe en PostgreSQL, bloquea o marca duplicidad exacta instantánea (`DUPLICATE_EXACT_FILE`).
3. **Análisis de Metadatos (`EXIF` / `XMP` / `PDF Info`):** Extrae campos `Creator`, `Producer`, `Software` y fechas de creación/modificación. Detecta herramientas de edición visual (`Adobe Photoshop`, `GIMP`, `Canva`, `CorelDRAW`, `iLovePDF`, editores PDF) emitiendo **alertas forenses con severidad y puntaje de riesgo** (`FORENSIC_EDITING_SOFTWARE_DETECTED`) para evitar falsos positivos en PDFs legítimos comprimidos.
4. **Duplicidad visual (`Perceptual Hash` / `pHash`):** Calcula un hash perceptual de 64 bits sobre imágenes (o página renderizada) y compara por **distancia de Hamming** ($\le 5$ bits) contra registros previos para detectar capturas de pantalla, renombrados o recomprimidos (`DUPLICATE_VISUAL_DOCUMENT`).

#### B. Fortalecimiento de Cédula Panameña (`cedula_identidad`)
1. **Normalización previa:** Elimina ceros a la izquierda en provincia, tomo y asiento (`08-0800-00123 → 8-800-123`) antes de validar y generar huellas de duplicidad.
2. **Sintaxis oficial y campos completos:** Mantiene validación de campos obligatorios (incluyendo soporte para `nombreCompleto` o `nombres`/`apellidos`, `numeroCedula`, `fechaNacimiento`, `fechaExpedicion`, `fechaExpiracion`, `nacionalidad`) y nomenclatura panameña oficial (`1–13`, `AV`, `PI`, `PE`, `E`, `N`).
3. **Control de duplicidad Ley-81-safe:** Calcula `HMAC-SHA256` sobre la cédula normalizada para detectar identidades ya registradas sin almacenar el número de cédula en texto plano.
4. **Lectura de reverso (QR / MRZ) y cruce de consistencia:** Decodifica el código QR trasero y/o la zona MRZ formato TD1 (ICAO 9303 con verificación de dígitos de control) y cruza número de cédula, nombre y fecha de nacimiento contra los datos del frente/declarados. Si hay discrepancia, reporta `IDENTITY_CROSSCHECK_MISMATCH`.

#### C. Fortalecimiento de Factura Panameña — SFEP / DGI (`factura_comercial`)
1. **Validación matemática ampliada de ITBMS:** Soporta las tasas fiscales vigentes en Panamá: **`0%` (exento), `7%` (general), `10%` (licores/hospedaje) y `15%` (tabaco)**, además de `subtotal + itbms == total` exacto al centavo ($\pm 0.01$).
2. **Validación matemática de RUC y Dígito Verificador (DV):** Verifica que el `dv` corresponda matemáticamente al `rucEmisor` según el algoritmo oficial módulo 11 de la DGI de Panamá.
3. **Extracción y validación de CUFE y QR (SFEP):** Valida la estructura oficial del **CUFE** (Código Único de Factura Electrónica, 66 caracteres `FE...`), extrae el código QR del archivo PDF/imagen verificando que apunte al dominio oficial de la DGI (`dgi-fep.mef.gob.pa`) y cruza los datos embebidos contra la factura declarada (`QR_DATA_MISMATCH`).
4. **Control de duplicidad compuesta:** Genera una huella `HMAC-SHA256` única combinando `rucNormalizado | numeroFactura | fechaEmision | total` para bloquear intentos de cobro o carga duplicada aunque se suba primero como PDF y luego como foto escaneada (`DUPLICATE_INVOICE_COMPOSITE`).

#### D. Nueva Interfaz de Carga de Archivos en `Veridoc.DemoClient`
El cliente web desacoplado evoluciona para soportar el flujo completo sin duplicar lógica de negocio:
1. **Modo dual de entrada:** Mantiene *Formulario / JSON* y añade un **panel de Carga de Archivos (Drag & Drop + selector)** para adjuntar PDF, JPG o PNG.
2. **Soporte anverso / reverso en Cédula:** Cuando el documento es `cedula_identidad`, habilita dos ranuras opcionales: *Frente del documento* y *Reverso (QR / MRZ)*. Para `factura_comercial`, habilita carga de *PDF o imagen de factura*.
3. **Vista previa y metadatos locales básicos:** Muestra nombre, tipo MIME, tamaño antes de subir y valida en UI únicamente el tamaño máximo (`10 MB`) y extensión permitida; todo análisis real ocurre en `Veridoc.API`.
4. **Panel de Resultados Enriquecido:**
   - **Veredicto principal** (`Válido` / `Inválido` / `Válido con Alertas Forenses`).
   - **Semáforo Forense y Risk Score (`0–100`):** Muestra `SHA-256`, `pHash`, software detectado en `EXIF/XMP/PDF` y alertas de manipulación visual.
   - **Tabla separada de Errores de Regla (`Errors`) vs. Advertencias Forenses (`Warnings`).**
   - **Bloque de Cruce QR / MRZ / CUFE:** Indica si el código trasero o el QR de la DGI coincidió con los datos del documento.
   - **Historial expandible** consultado desde PostgreSQL.

### 3.3. Fuera de Alcance Actual
- Agentes de IA, LLMs o RAG.
- Certificación legal o toma automática de decisiones crediticias/bancarias.
- Almacenamiento permanente de imágenes o PDFs originales en disco/S3/BD.
- Scraping no oficial contra portales gubernamentales protegidos por CAPTCHA (la consulta viva a DGI queda preparada únicamente como interfaz `IDgiVerificationClient` para integración futura vía PAC autorizado).
- Arquitectura de múltiples microservicios, colas de mensajes o gRPC.

---

## 4. Contratos de API (v1.0 y v2.0)

### 4.1. Endpoints del Sistema

| Método | Ruta | Autenticación | Contenido / Límite | Estado | Descripción |
| :--- | :--- | :--- | :--- | :---: | :--- |
| `GET` | `/api/health` | Público | — | v1.0 | Estado operativo de la API. |
| `POST` | `/api/validations` | `X-Api-Key` | `application/json` (`<= 64 KB`) | v1.0 + Fase 1 | Validación de datos estructurados JSON y duplicidad HMAC. |
| `POST` | `/api/validations/with-file` | `X-Api-Key` | `multipart/form-data` (`<= 10 MB`) | v2.0 (Fase 2–3) | Validación combinada: análisis forense + QR/MRZ + reglas de negocio. |
| `GET` | `/api/validations/document-types` | `X-Api-Key` | JSON | v1.0 + v2.0 | Catálogo vivo de tipos documentales y reglas activas. |
| `GET` | `/api/validations/history` | `X-Api-Key` | JSON (`limit=1..100`) | v1.0 + v2.0 | Historial de auditoría y nivel de riesgo sin PII. |

### 4.2. Contrato de Respuesta Unificado (`ValidationResponseDto` v2.0)

```json
{
  "isValid": true,
  "documentType": "factura_comercial",
  "validatedAtUtc": "2026-11-30T20:00:00Z",
  "riskLevel": "Medium",
  "riskScore": 35,
  "forensics": {
    "fileSha256": "e3b0c44298fc1c149afbf4c8996fb924...",
    "perceptualHash": "f8e4c2a190b7d31e",
    "detectedSoftware": "iLovePDF",
    "qrDecoded": true,
    "mrzDecoded": false,
    "crossCheckMatched": true
  },
  "errors": [],
  "warnings": [
    {
      "field": "file.metadata",
      "code": "FORENSIC_EDITING_SOFTWARE_DETECTED",
      "severity": "Warning",
      "message": "El archivo presenta metadatos del procesador 'iLovePDF'. Se recomienda revisión visual."
    }
  ]
}
```

### Diferencia entre Error de Negocio, Alerta Forense y Error Técnico
- **Error de Negocio (`Errors`, HTTP `200 OK`, `isValid: false`):** Incumplimiento objetivo de reglas (campo faltante, DV inválido, suma matemática incorrecta, documento vencido, duplicidad exacta/compuesta, discrepancia QR/MRZ).
- **Alerta Forense (`Warnings`, HTTP `200 OK`, `riskLevel` elevado):** Indicadores heurísticos de posible edición (ej. `iLovePDF`, `Canva`, fechas EXIF alteradas) que elevan el `riskScore` para revisión humana sin generar falsos rechazos automáticos.
- **Solicitud Inválida (HTTP `400` / `413` / `415`):** JSON mal formado, archivo corrupto, Magic Bytes no permitidos o tamaño superior a `10 MB`.
- **Error Técnico (HTTP `500`):** Fallo inesperado o de base de datos, siempre envuelto en `ApiErrorResponseDto` con `CorrelationId` y sin filtrar secretos.

---

## 5. Privacidad, Seguridad y Cumplimiento (Ley 81 de 2019 — Panamá)

1. **Procesamiento de archivos 100 % en memoria:** Los PDFs e imágenes recibidos en `/api/validations/with-file` se leen en `MemoryStream`, se analizan y se descartan al finalizar la petición. Nunca se escriben en disco ni se almacenan en PostgreSQL.
2. **Minimización de datos y seudonimización:** Para detectar duplicados de identidad o facturas sin guardar datos personales en claro, se persisten únicamente **huellas criptográficas `HMAC-SHA256`** (con clave secreta de servidor fuera de Git), `SHA-256` del archivo y `pHash` de 64 bits.
3. **Hardening HTTP:**
   - Límite de `64 KB` preservado para rutas JSON; límite de `10 MB` restringido exclusivamente a `POST /api/validations/with-file`.
   - Validación estricta de **Magic Bytes** antes de invocar librerías de imágenes o PDF.
   - Autenticación `X-Api-Key` en tiempo constante, Rate Limiting por IP y cabeceras de seguridad (`CSP`, `X-Content-Type-Options`, `X-Frame-Options`, `no-store`).
4. **Datos de prueba 100 % ficticios:** Ningún caso de prueba, archivo de ejemplo, log o captura del repositorio debe contener cédulas, RUCs o facturas reales de personas o empresas.

---

## 6. Reglas de Diseño e Instrucciones para Antigravity

Al trabajar en este repositorio:
1. Mantén compatibilidad retroactiva con los contratos de v1.0 y las 41 pruebas existentes.
2. Divide toda evolución de v2.0 en las 4 fases definidas en [Veridoc_ADR_y_Planificacion.md](Veridoc_ADR_y_Planificacion.md).
3. Mantén controladores delgados; separa responsabilidades en `Validators/`, `Forensics/`, `Extraction/`, `Services/` y `Data/`.
4. Justifica cada paquete NuGet nuevo y prefiere librerías puras de .NET multiplataforma (`MetadataExtractor`, `UglyToad.PdfPig`, `SixLabors.ImageSharp`, `CoenM.ImageSharp.ImageHash`, `ZXing.Net`).
5. Nunca dupliques lógica de validación ni forense en `Veridoc.DemoClient`; el frontend solo sube archivos/datos y renderiza la respuesta de `Veridoc.API`.
6. Nunca afirmes que una funcionalidad o prueba pasó sin haberla ejecutado con `dotnet test Veridoc.slnx`.
7. Protege siempre la Ley 81 de 2019: cero PII en logs, cero archivos originales persistidos, solo hashes y metadatos de auditoría.
