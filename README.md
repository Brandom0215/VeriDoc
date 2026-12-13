# VeriDoc API (v2.0)

Servicio backend RESTful desarrollado en **C# (.NET 10)**, **ASP.NET Core Web API**, **Entity Framework Core 10** y **PostgreSQL 16 (Supabase)** para validar documentos panameños (Cédula de Identidad y Factura Comercial SFEP/DGI) mediante reglas deterministas de negocio, análisis forense **100 % en memoria RAM** y minimización de datos (**Ley 81 de 2019 de Panamá**).

> **Guardarraíl funcional:** VeriDoc comprueba únicamente las condiciones técnicas, matemáticas, estructurales y forenses expresadas en sus reglas implementadas. No certifica autenticidad legal ante el Tribunal Electoral ni la DGI y no toma decisiones financieras.

---

## 1. Requisitos y Versiones

| Herramienta | Versión Recomendada | Uso |
| :--- | :--- | :--- |
| **.NET SDK** | `10.0.x` | Compilar, ejecutar `Veridoc.API` y correr pruebas `Veridoc.Tests` |
| **PostgreSQL** | `16.x` (**Supabase Cloud**) | Persistencia relacional (`6` tablas en esquema `public`, inicializadas por `DbInitializer`) |
| **Docker / Compose** | Docker `24+` | Ejecutar `Veridoc.API` en un contenedor limpio conectado a Supabase |
| **Postman / Insomnia** | Reciente | Ejecutar `postman/VeriDoc_API.postman_collection.json` |

---

## 2. Estructura de la Solución

```text
VeriDoc/
├── Dockerfile                                    # Imagen multi-stage .NET 10 (usuario no-root)
├── docker-compose.yml                            # Entorno limpio: contenedor Veridoc.API conectado a Supabase
├── .env.example                                  # Plantilla de variables para Docker (sin credenciales)
├── postman/
│   ├── VeriDoc_API.postman_collection.json       # Colección de pruebas funcionales, roles y CRUD
│   └── VeriDoc_Local.postman_environment.json    # Ambiente local para Postman
├── Veridoc.API/                                  # Servicio Backend Principal (ASP.NET Core Web API)
│   ├── Controllers/                              # Endpoints REST (HealthController, ValidationsController)
│   ├── DTOs/                                     # Contratos JSON y multipart de entrada/salida
│   ├── Feedback/                                 # Códigos únicos, mensajes amigables y ApiErrorFactory
│   ├── Models/                                   # 6 entidades EF Core mapeadas a PostgreSQL
│   ├── Services/                                 # ValidationService y FingerprintService (HMAC/SHA-256)
│   ├── Forensics/                                # Magic Bytes, malware (EicarDemo/ClamAV), PDF activo, pHash y relevancia
│   ├── Extraction/                               # QR/MRZ TD1 (ICAO 9303), CrossCheck, PDF nativo y puertos OCR/DGI
│   ├── Validators/                               # Motor determinista Strategy (Cédula y Factura Comercial)
│   ├── Data/                                     # VeridocDbContext, DbInitializer (DDL + CHECK + seed) y FingerprintStore
│   ├── Middlewares/                              # GlobalExceptionMiddleware, SecurityHeadersMiddleware, ApiKeyAuthMiddleware
│   ├── appsettings.json                          # Configuración base sin credenciales
│   ├── appsettings.Development.example.json      # Plantilla local sin secretos
│   ├── Veridoc.API.http                          # Solicitudes rápidas para VS Code / Visual Studio
│   └── Program.cs                                # DI, Kestrel hardening, Rate Limiting, CORS, Swagger y pipeline HTTP
├── Veridoc.Tests/                                # Suite automatizada en xUnit
├── Veridoc.DemoClient/                           # Cliente web desacoplado (HTML5 + CSS3 + JS modular)
├── documents/entrega/                            # Documentación técnica y de entrega
└── Veridoc.slnx                                  # Solución .NET
```

---

## 3. Tipos de Documentos y Reglas (20 Reglas Activas)

- **Cédula de Identidad (`cedula_identidad` — 9 reglas):** `REQUIRED_FIELD` (máx. 30 caracteres en texto), `INVALID_CEDULA_FORMAT` (normalización de ceros líderes + nomenclatura panameña), `INVALID_BIRTH_DATE`, `UNDERAGE_HOLDER` (≥ 18 años), `INCONSISTENT_ISSUE_EXPIRY_DATES`, `DOCUMENT_EXPIRED`, `DUPLICATE_DOCUMENT_DETECTED` (`HMAC-SHA256`), `INVALID_MRZ_CHECKSUM` (ICAO 9303 TD1) e `IDENTITY_CROSSCHECK_MISMATCH`.
- **Factura Comercial (`factura_comercial` — 11 reglas):** `REQUIRED_FIELD`, `INVALID_FORMAT` (`FAC-XXXX`, RUC, `USD`/`PAB`), `INVALID_RUC_DV` (Módulo 11 DGI), `OUT_OF_RANGE_AMOUNT`, `INCONSISTENT_TOTAL`, `INCONSISTENT_TAX_RATE` (`0%`, `7%`, `10%`, `15%`), `INCONSISTENT_INVOICE_DATES`, `INVALID_CUFE_FORMAT` (66 caracteres `FE...`), `INVALID_DGI_QR_DOMAIN` (`https://dgi-fep.mef.gob.pa`), `DUPLICATE_INVOICE_COMPOSITE` (`HMAC-SHA256`) y `QR_DATA_MISMATCH`.

---

## 4. Endpoints Principales

| Método | Ruta | Rol / Auth | Propósito | Códigos HTTP |
| :--- | :--- | :---: | :--- | :--- |
| `GET` | `/api/health` | Público | Estado operativo del servicio. | `200` |
| `GET` | `/api/validations/document-types` | `Validator` / `Admin` | Catálogo de documentos y 20 reglas (sincronizado con PostgreSQL). | `200`, `401`, `429` |
| `POST` | `/api/validations` | `Validator` / `Admin` | Valida JSON (`<= 64 KB`), detecta duplicados HMAC y guarda auditoría. | `200`, `400`, `401`, `429`, `500` |
| `POST` | `/api/validations/with-file` | `Validator` / `Admin` | Analiza PDF/JPG/PNG (`<= 10 MB`) en RAM + forense + QR/MRZ + reglas. | `200`, `400`, `401`, `413`, `415`, `429`, `500`, `503` |
| `GET` | `/api/validations/history?limit=20` | `Validator` / `Admin` | Historial reciente en PostgreSQL sin PII (`limit` 1..100). | `200`, `401`, `429`, `500`, `503` |
| `GET` | `/api/validations/{id}` | `Validator` / `Admin` | Detalle completo de una validación (errores, advertencias, forense y huellas). | `200`, `400`, `401`, `404`, `503` |
| `PATCH` | `/api/validations/document-types/{documentType}/rules/{ruleCode}` | **`Admin`** | Actualiza estado (`active`) o `description` de una regla en `reglas_validacion`. | `200`, `400`, `401`, `403`, `404`, `503` |
| `DELETE` | `/api/validations/{id}` | **`Admin`** | Elimina una validación y sus hijos en cascada (`ON DELETE CASCADE`). | `204`, `400`, `401`, `403`, `404`, `503` |

---

## 5. Instalación y Ejecución

### Opción A — Desarrollo Local con .NET 10 (conectado a Supabase)
1. Copie la plantilla local sin secretos y configure su URL de Supabase y claves:
   ```powershell
   Copy-Item Veridoc.API/appsettings.Development.example.json Veridoc.API/appsettings.Development.json
   ```
   Complete en `appsettings.Development.json` (ignorado en Git):
   - `ConnectionStrings:PostgreSqlConnection` (URI de Supabase)
   - `Authentication:ApiKey` (rol `Validator`) y `Authentication:AdminApiKey` (rol `Admin`)
   - `Security:FingerprintHmacKey`
2. Inicie la API (`DbInitializer` asegura las 6 tablas, las 7 restricciones `CHECK` y el catálogo de 20 reglas automáticamente en Supabase):
   ```powershell
   dotnet restore Veridoc.slnx
   dotnet run --project Veridoc.API
   ```
   - API: `http://localhost:5197`
   - Swagger UI: `http://localhost:5197/swagger`

### Opción B — Entorno Limpio con Contenedor Docker (conectado a Supabase)
> El contenedor no incluye `appsettings.Development.json` por seguridad; en su lugar, Docker Compose lee las variables desde un archivo `.env` local (ignorado en Git).
```powershell
Copy-Item .env.example .env
# Edite .env y coloque su URL de Supabase en POSTGRES_CONNECTION_STRING
docker compose up --build -d
docker compose ps
```
> Para detener el contenedor: `docker compose down`.

### Pruebas Automatizadas y Postman
- **xUnit:** `dotnet test Veridoc.slnx --configuration Release --verbosity normal`
- **Postman / Insomnia:** importe `postman/VeriDoc_API.postman_collection.json` y `postman/VeriDoc_Local.postman_environment.json`.
- **Cliente web:** abra `Veridoc.DemoClient/index.html` en el navegador (o *Live Server*).

---

## 6. Solución de Problemas Frecuentes

| Síntoma | Causa | Solución |
| :--- | :--- | :--- |
| `401 MISSING_API_KEY` / `INVALID_API_KEY` | Falta `X-Api-Key` o no coincide con la configurada. | Envíe la clave configurada en `appsettings.Development.json` o `.env`. |
| `403 INSUFFICIENT_PERMISSIONS` | Se intentó ejecutar `PATCH` o `DELETE` con clave de rol `Validator`. | Use la clave configurada en `Authentication:AdminApiKey`. |
| `503 DATABASE_UNAVAILABLE` | PostgreSQL/Supabase no responde o falta `PostgreSqlConnection`. | Verifique conectividad y la cadena de conexión. |
| `NU1301` (`PartialChain` en `dotnet restore`) | Reloj del sistema desincronizado o proxy interceptando TLS. | Sincronice la fecha/hora del sistema y reejecute `dotnet restore`. |
| `413` / `415` en `/with-file` | Archivo mayor a `10 MB` o *Magic Bytes* no coinciden con PDF/JPG/PNG. | Use archivos originales válidos menores a `10 MB`. |
| Error de sentencias preparadas en Supabase (`6543`) | Pooler Supavisor incompatible con `AutoPrepare`. | Use el formato URI `postgresql://...pooler.supabase.com:6543/postgres`; `PostgresConnectionStringHelper` configura `SSL Mode=Require` y `MaxAutoPrepare=0`. |
