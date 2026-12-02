# Veridoc API

Servicio backend RESTful desarrollado en **C# (.NET 10)**, **ASP.NET Core Web API** y **PostgreSQL**, diseñado para validar información estructurada de documentos en formato JSON mediante un motor de reglas de negocio programadas.

> **Guardarraíl funcional:** Veridoc comprueba únicamente las condiciones expresadas en las reglas implementadas (campos obligatorios, formatos, límites e inconsistencias entre campos). No certifica autenticidad legal, no verifica veracidad en el mundo real ni toma decisiones financieras.

---

## 1. Estructura de la Solución

```text
VeriDoc/
├── Veridoc.API/                  # Servicio Backend Principal (ASP.NET Core Web API)
│   ├── Controllers/              # Endpoints REST (HealthController, ValidationsController)
│   ├── DTOs/                     # Contratos de entrada/salida y catálogo de metadatos
│   ├── Feedback/                 # Códigos centralizados, mensajes sencillos y ApiErrorFactory
│   ├── Models/                   # Entidades de persistencia para PostgreSQL (EF Core)
│   ├── Services/                 # Orquestación de validación y auditoría (ValidationService)
│   ├── Forensics/                # Seguridad en RAM, Magic Bytes, PDF activo y escáner malware
│   ├── Extraction/               # Decodificación QR/MRZ TD1, cruce anti-alteración, PDF nativo y puertos OCR/DGI
│   ├── Validators/               # Reglas por tipo documental (Cédula y Factura Comercial)
│   ├── Data/                     # VeridocDbContext y DbInitializer (auto-seed del catálogo)
│   ├── Middlewares/              # Manejo global de errores (500/503/413/415) y autenticación X-Api-Key (401)
│   └── Program.cs                # Configuración de DI, CORS, OpenAPI/Swagger y pipeline HTTP
├── Veridoc.Tests/                # Suite de 102 pruebas automatizadas en xUnit
├── Veridoc.DemoClient/           # Cliente web externo e independiente (HTML + CSS + JS modular)
│   ├── index.html
│   ├── styles.css
│   └── js/                       # Módulos por responsabilidad (config, feedback/, api/, ui/, app.js)
├── documents/
│   ├── Veridoc_Contexto.md                      # Contexto funcional, técnico y decisiones del MVP
│   ├── Veridoc_Arquitectura_y_Diagramas.md      # Diagramas C4, Flujo y Modelo Entidad-Relación
│   ├── Veridoc_ADR_y_Planificacion.md           # Decisiones de arquitectura (ADR), cronograma y riesgos
│   ├── Veridoc_Matriz_Casos_De_Prueba.md        # Matriz detallada de pruebas automatizadas
│   ├── Veridoc_Guia_Pruebas_Seguridad_Archivos.md # Guía y comandos para probar la seguridad de archivos
│   └── Veridoc_Reglas_Codigo_y_Feedback.md      # Reglas de código optimizado y mensajes para el usuario
└── Veridoc.slnx                            # Solución de Visual Studio
```

---

## 2. Tipos de Documentos y Reglas del MVP

### A. Cédula de Identidad (`cedula_identidad`)
- **Campos esperados:** `numeroCedula`, `nombreCompleto`, `fechaNacimiento`, `fechaExpedicion`, `fechaExpiracion`, `nacionalidad`.
- **6 Reglas implementadas:**
  1. `REQUIRED_FIELD`: Todos los campos son obligatorios.
  2. `INVALID_CEDULA_FORMAT`: Nomenclatura de cédula panameña (`8-888-8888`, `PE-12-345`, `E-8-123456`, `N-10-1234`, `1-AV-12-345`).
  3. `INVALID_BIRTH_DATE`: Formato `YYYY-MM-DD`, no futura y edad máxima razonable ($\le 120$ años).
  4. `UNDERAGE_HOLDER`: Titular mayor de edad ($\ge 18$ años cumplidos).
  5. `INCONSISTENT_ISSUE_EXPIRY_DATES`: `fechaExpedicion > fechaNacimiento` (no futura) y `fechaExpiracion > fechaExpedicion`.
  6. `DOCUMENT_EXPIRED`: Documento vigente (`fechaExpiracion >= fecha actual`).

### B. Factura Comercial (`factura_comercial`)
- **Campos esperados:** `numeroFactura`, `rucEmisor`, `nombreCliente`, `fechaEmision`, `fechaVencimiento`, `subtotal`, `itbms`, `total`, `moneda`.
- **6 Reglas implementadas:**
  1. `REQUIRED_FIELD`: Todos los campos de texto y numéricos son obligatorios.
  2. `INVALID_FORMAT`: `numeroFactura` con patrón `FAC-XXXX`, `rucEmisor` con estructura válida de RUC y `moneda` en `USD` o `PAB`.
  3. `OUT_OF_RANGE_AMOUNT`: `subtotal > 0`, `itbms >= 0`, `total > 0`.
  4. `INCONSISTENT_TOTAL`: Consistencia aritmética exacta (`subtotal + itbms == total`).
  5. `INCONSISTENT_TAX_RATE`: Congruencia del ITBMS al $0\%$ (exento) o $7\%$ del `subtotal` ($\pm 0.01$).
  6. `INCONSISTENT_INVOICE_DATES`: Formato `YYYY-MM-DD`, `fechaEmision` no futura y `fechaVencimiento >= fechaEmision`.

---

## 3. Endpoints Principales

| Método | Ruta | Autenticación | Descripción |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/health` | Público | Verifica la disponibilidad operativa del servicio. |
| `POST` | `/api/validations` | `X-Api-Key` | Evalúa un documento JSON (`<= 64 KB`) y devuelve `isValid` y la lista `errors`. |
| `POST` | `/api/validations/with-file` | `X-Api-Key` | Evalúa un archivo (`<= 10 MB`, PDF/JPG/PNG) + JSON en RAM con análisis forense y de seguridad. |
| `GET` | `/api/validations/document-types` | `X-Api-Key` | Devuelve los tipos de documentos soportados y el catálogo de sus reglas. |
| `GET` | `/api/validations/history?limit=20` | `X-Api-Key` | Consulta en PostgreSQL el historial de validaciones (cumple minimización de datos Ley 81). |

---

## 4. Seguridad y Análisis Forense de Archivos en RAM

El endpoint `POST /api/validations/with-file` procesa archivos PDF e imágenes **100 % en memoria (`MemoryStream`)** sin almacenarlos en disco (Ley 81 de 2019), aplicando las siguientes verificaciones en orden:

- **Límites y Magic Bytes (`MagicBytesValidator`):** Límite de `10 MB` (aislado del límite `64 KB` de JSON), control de dimensiones en imágenes y validación de firma binaria real (`%PDF-`, JPEG, PNG → `HTTP 415` si no coincide).
- **Escaneo de malware (`IMalwareScannerService`):** Se ejecuta antes de abrir el archivo con `PdfPig` o `ImageSharp`. Incluye modo de demostración (`EicarDemo`) para detectar la firma inocua estándar **EICAR** y cliente TCP `INSTREAM` (`ClamAv`) configurable en `appsettings.json`.
- **Inspección de contenido activo PDF (`PdfActiveContentInspector`):** Analiza diccionarios internos del PDF con `PdfPig` para bloquear acciones peligrosas (`/JavaScript`, `/JS`, `/Launch`, `/OpenAction`, `/AA`, `/EmbeddedFile`, `/RichMedia`) sin falsos positivos sobre texto normal.
- **Forense y duplicidad (`FileForensicsService`):** Calcula `SHA-256`, `pHash` (distancia de Hamming $\le 5$) y revisa metadatos `EXIF/XMP/PDF` para generar alertas (`Warnings`) y `RiskScore`.
- **Decodificación QR / MRZ y cruce anti-alteración (`Extraction/`):** Decodifica códigos QR SFEP y reverso de cédula (`ZXing.Net.Bindings.ImageSharp.V3`), valida dígitos de control **MRZ TD1 (ICAO 9303)** y contrasta los datos contra los declarados (`QR_DATA_MISMATCH`, `IDENTITY_CROSSCHECK_MISMATCH`, `INVALID_MRZ_CHECKSUM`).
- **Extracción automática PDF nativo y puertos externos (`LocalPdfTextExtractor`, `IOcrExtractionProvider`, `IDgiVerificationClient`):** Permite subir facturas electrónicas PDF nativas sin captura manual (`extractedDocument` solo en respuesta HTTP, nunca persistido por Ley 81) y deja listos los puertos desacoplados para OCR Cloud y PAC autorizado.

> Para ver el paso a paso y el comando de generación de archivos de prueba inocuos, consulte [documents/Veridoc_Guia_Pruebas_Seguridad_Archivos.md](documents/Veridoc_Guia_Pruebas_Seguridad_Archivos.md).

---

## 5. Cómo Ejecutar el Proyecto

### Paso 1: Levantar PostgreSQL (Opcional para pruebas en memoria, requerido para historial)
```powershell
docker compose up -d
```

### Paso 2: Iniciar `Veridoc.API`
Configure su clave `Authentication:ApiKey` en un archivo local excluido de Git (`appsettings.Development.json`, User Secrets o variables de entorno) e inicie desde Visual Studio (F5) o terminal:
```powershell
dotnet run --project Veridoc.API
```
- URL HTTP local por defecto: `http://localhost:5197`
- Documentación Swagger UI: `http://localhost:5197/swagger`

### Paso 3: Usar el Cliente Externo de Demostración (`Veridoc.DemoClient`)
Abra el archivo `Veridoc.DemoClient/index.html` directamente en cualquier navegador web (o mediante *Live Server*). El cliente se conecta vía HTTP/CORS a `http://localhost:5197` enviando su cabecera `X-Api-Key` configurada.

### Paso 4: Ejecutar las Pruebas Automatizadas (102 casos en xUnit)
```powershell
dotnet test Veridoc.slnx
```
