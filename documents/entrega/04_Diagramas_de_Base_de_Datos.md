# Diagramas de Base de Datos — VeriDoc API (v2.0)

| Campo | Detalle |
| :--- | :--- |
| **Proyecto** | VeriDoc API — Validación Documental, Forense en RAM y Antifraude |
| **Motor de Base de Datos** | PostgreSQL 16 (Alojado en Supabase Cloud / Compatible local) |
| **ORM** | Entity Framework Core 10 (`Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3) |
| **Esquema** | `public` (**6 tablas** con evolución idempotente `ALTER TABLE ... IF NOT EXISTS`) |
| **Equipo** | Brandom Arcia, Luis `[Apellido]`, Anthony `[Apellido]` |
| **Fecha** | `[DD/MM/AAAA]` |

---

## 1. Principio Rector de Diseño (Ley 81 de 2019 de Panamá)

En **VeriDoc v2.0**, el modelo relacional creció de 4 a **6 tablas** manteniendo intacto el principio estricto de **minimización de datos personales y cero persistencia binaria**:

1. **Catálogo (`tipos_documento`, `reglas_validacion`):** sincronizado automáticamente al arrancar desde `DbInitializer.cs` (2 tipos documentales y 17 reglas totales).
2. **Auditoría con nivel de riesgo (`validaciones`, `detalles_error`):** registra veredicto, conteo de errores y advertencias (`TotalAdvertencias`), `NivelRiesgo` (`Low`/`Medium`/`High`), `PuntajeRiesgo` (`0–100`) y severidad por hallazgo (`Error`/`Warning`), **sin guardar el cuerpo del documento ni datos personales**.
3. **Antifraude y Forense sin PII ni archivos (`huellas_documentales`, `reportes_forenses`):** almacena únicamente metadatos técnicos del archivo analizado en RAM (MIME real, tamaño, software detectado, flags QR/MRZ/cruce) y huellas irreversibles (`IDENTITY_HMAC`, `INVOICE_COMPOSITE_HMAC`, `FILE_SHA256`, `IMAGE_PHASH`). **Ningún PDF ni fotografía se guarda jamás en disco ni en PostgreSQL.**

---

## 2. Modelo Conceptual (6 Entidades)

```mermaid
flowchart LR
    TD["TIPO DE DOCUMENTO\n(Catálogo: cédula, factura)"]
    RV["REGLA DE VALIDACIÓN\n(Catálogo: 17 reglas totales)"]
    VAL["VALIDACIÓN\n(Auditoría + Nivel y Puntaje de Riesgo)"]
    ERR["DETALLE DE ERROR\n(Errores y Advertencias con Severidad)"]
    HUE["HUELLA DOCUMENTAL\n(HMAC-SHA256, SHA-256, pHash sin PII)"]
    FOR["REPORTE FORENSE\n(Metadatos del archivo en RAM y QR/MRZ)"]

    TD -->|"1 a N (define)"| RV
    TD -->|"0..1 a N (clasifica)"| VAL
    VAL -->|"1 a N (contiene)"| ERR
    VAL -->|"1 a N (genera)"| HUE
    VAL -->|"1 a 0..1 (adjunta)"| FOR
```

---

## 3. Modelo Entidad-Relación (Lógico / Físico en PostgreSQL v2.0)

```mermaid
erDiagram
    tipos_documento ||--o{ reglas_validacion : "tiene configuradas (CASCADE)"
    tipos_documento |o--o{ validaciones : "clasifica (SET NULL)"
    validaciones ||--o{ detalles_error : "registra errores y warnings (CASCADE)"
    validaciones ||--o{ huellas_documentales : "genera huellas anti-duplicado (CASCADE)"
    validaciones |o--o| reportes_forenses : "adjunta reporte forense 1:1 (CASCADE)"

    tipos_documento {
        integer Id PK "IDENTITY"
        varchar_64 Codigo UK "NOT NULL, UNIQUE"
        varchar_150 Nombre "NOT NULL"
        boolean Activo "NOT NULL"
        timestamptz FechaCreacionUtc "NOT NULL"
    }

    reglas_validacion {
        integer Id PK "IDENTITY"
        integer TipoDocumentoId FK "NOT NULL -> tipos_documento.Id"
        varchar_80 Codigo "NOT NULL, UK compuesta"
        varchar_150 Nombre "NOT NULL"
        varchar_500 Descripcion "NOT NULL"
        boolean Activa "NOT NULL"
    }

    validaciones {
        integer Id PK "IDENTITY"
        integer TipoDocumentoId FK "NULLABLE -> tipos_documento.Id"
        varchar_64 CodigoTipoDocumento "NOT NULL"
        boolean EsValido "NOT NULL"
        integer TotalErrores "NOT NULL"
        integer TotalAdvertencias "NOT NULL DEFAULT 0"
        varchar_20 NivelRiesgo "NOT NULL DEFAULT Low"
        integer PuntajeRiesgo "NOT NULL DEFAULT 0"
        varchar_64 CorrelationId "NOT NULL, INDEX"
        timestamptz FechaValidacionUtc "NOT NULL, INDEX"
    }

    detalles_error {
        integer Id PK "IDENTITY"
        integer ValidacionId FK "NOT NULL -> validaciones.Id"
        varchar_100 Campo "NOT NULL"
        varchar_80 CodigoRegla "NOT NULL"
        varchar_20 Severidad "NOT NULL DEFAULT Error"
        varchar_500 Mensaje "NOT NULL"
    }

    huellas_documentales {
        integer Id PK "IDENTITY"
        integer ValidacionId FK "NOT NULL -> validaciones.Id"
        varchar_64 CodigoTipoDocumento "NOT NULL"
        varchar_40 TipoHuella "NOT NULL (HMAC, SHA256, PHASH)"
        varchar_64 ValorHash "NOT NULL, INDEX"
        bigint ValorPHashBits "NULLABLE (64 bits para Hamming)"
        timestamptz FechaRegistroUtc "NOT NULL"
    }

    reportes_forenses {
        integer Id PK "IDENTITY"
        integer ValidacionId FK "NOT NULL, UNIQUE -> validaciones.Id"
        varchar_100 TipoMimeReal "NOT NULL"
        bigint TamanoBytes "NOT NULL"
        varchar_150 SoftwareDetectado "NULLABLE"
        boolean QrDecodificado "NOT NULL"
        boolean MrzDecodificado "NOT NULL"
        boolean CruceCoincidente "NULLABLE"
    }
```

---

## 4. Diccionario de Datos (Tablas y Columnas v2.0)

### 4.1 `public.tipos_documento` y `public.reglas_validacion`
Almacenan el catálogo maestro (`cedula_identidad`, `factura_comercial`) y sus 17 reglas activas con índice único compuesto `IX_reglas_validacion_TipoDocumentoId_Codigo`.

### 4.2 `public.validaciones` (Extendida en v2.0)

| Columna | Tipo PostgreSQL | Restricciones | Descripción |
| :--- | :--- | :--- | :--- |
| `Id` | `integer` | `PRIMARY KEY`, `IDENTITY` | Identificador único de la validación. |
| `TipoDocumentoId` | `integer` | `NULL`, `FK -> tipos_documento(Id) ON DELETE SET NULL` | Relación opcional al catálogo. |
| `CodigoTipoDocumento` | `character varying(64)` | `NOT NULL` | Tipo documental evaluado. |
| `EsValido` | `boolean` | `NOT NULL` | `true` si `TotalErrores == 0`. |
| `TotalErrores` | `integer` | `NOT NULL` | Conteo de incumplimientos duros (`Error`). |
| `TotalAdvertencias` | `integer` | `NOT NULL DEFAULT 0` | Conteo de alertas forenses (`Warning`) en v2.0. |
| `NivelRiesgo` | `character varying(20)` | `NOT NULL DEFAULT 'Low'` | Clasificación final (`Low`, `Medium`, `High`). |
| `PuntajeRiesgo` | `integer` | `NOT NULL DEFAULT 0` | Puntaje de riesgo acumulado (`0` a `100`). |
| `CorrelationId` | `character varying(64)` | `NOT NULL`, `INDEX` | Identificador sanitizado de trazabilidad HTTP. |
| `FechaValidacionUtc` | `timestamp with time zone` | `NOT NULL`, `INDEX` | Fecha y hora UTC exacta. |

### 4.3 `public.detalles_error` (Extendida en v2.0)

| Columna | Tipo PostgreSQL | Restricciones | Descripción |
| :--- | :--- | :--- | :--- |
| `Id` | `integer` | `PRIMARY KEY`, `IDENTITY` | Identificador del hallazgo. |
| `ValidacionId` | `integer` | `NOT NULL`, `FK -> validaciones(Id) ON DELETE CASCADE`, `INDEX` | Validación padre. |
| `Campo` | `character varying(100)` | `NOT NULL` | Campo o sección afectada (`numeroCedula`, `file.metadata`, etc.) sin valor personal. |
| `CodigoRegla` | `character varying(80)` | `NOT NULL` | Código de regla o alerta (`INVALID_RUC_DV`, `FORENSIC_EDITING_SOFTWARE_DETECTED`, etc.). |
| `Severidad` | `character varying(20)` | `NOT NULL DEFAULT 'Error'` | Distingue error duro (`Error`) de alerta forense (`Warning`). |
| `Mensaje` | `character varying(500)` | `NOT NULL` | Descripción amigable sin PII. |

### 4.4 `public.huellas_documentales` (Nueva en v2.0)

| Columna | Tipo PostgreSQL | Restricciones | Descripción |
| :--- | :--- | :--- | :--- |
| `Id` | `integer` | `PRIMARY KEY`, `IDENTITY` | Identificador de la huella. |
| `ValidacionId` | `integer` | `NOT NULL`, `FK -> validaciones(Id) ON DELETE CASCADE` | Validación que originó la huella. |
| `CodigoTipoDocumento` | `character varying(64)` | `NOT NULL` | Tipo documental (`cedula_identidad` o `factura_comercial`). |
| `TipoHuella` | `character varying(40)` | `NOT NULL` | `IDENTITY_HMAC`, `INVOICE_COMPOSITE_HMAC`, `FILE_SHA256` o `IMAGE_PHASH`. |
| `ValorHash` | `character varying(64)` | `NOT NULL`, `INDEX (TipoHuella, ValorHash)` | Hash hexadecimal irreversible (64 chars SHA-256/HMAC o 16 chars pHash). |
| `ValorPHashBits` | `bigint` | `NULL` | Entero 64 bits para calcular distancia de Hamming (`BitOperations.PopCount`) en memoria. |
| `FechaRegistroUtc` | `timestamp with time zone` | `NOT NULL` | Marca temporal UTC de registro. |

### 4.5 `public.reportes_forenses` (Nueva en v2.0)

| Columna | Tipo PostgreSQL | Restricciones | Descripción |
| :--- | :--- | :--- | :--- |
| `Id` | `integer` | `PRIMARY KEY`, `IDENTITY` | Identificador del reporte forense. |
| `ValidacionId` | `integer` | `NOT NULL`, `UNIQUE`, `FK -> validaciones(Id) ON DELETE CASCADE` | Relación 1:1 con la validación con archivo. |
| `TipoMimeReal` | `character varying(100)` | `NOT NULL` | Tipo MIME validado por *Magic Bytes* (`application/pdf`, `image/jpeg`, `image/png`). |
| `TamanoBytes` | `bigint` | `NOT NULL` | Tamaño del archivo analizado en RAM. |
| `SoftwareDetectado` | `character varying(150)` | `NULL` | Software hallado en `EXIF/XMP/PDF` (`Adobe Photoshop`, `iLovePDF`, etc.). |
| `QrDecodificado` | `boolean` | `NOT NULL` | Indica si se decodificó un código QR. |
| `MrzDecodificado` | `boolean` | `NOT NULL` | Indica si se decodificó una zona MRZ TD1. |
| `CruceCoincidente` | `boolean` | `NULL` | Resultado del cruce anti-alteración (`true`, `false`, o `NULL` si no aplicó). |

---

## 5. Script DDL Idempotente Real (`DbInitializer.cs` v2.0)

```sql
CREATE TABLE IF NOT EXISTS public.tipos_documento (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    "Codigo" character varying(64) NOT NULL,
    "Nombre" character varying(150) NOT NULL,
    "Activo" boolean NOT NULL,
    "FechaCreacionUtc" timestamp with time zone NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_tipos_documento_Codigo"
    ON public.tipos_documento ("Codigo");

CREATE TABLE IF NOT EXISTS public.reglas_validacion (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    "TipoDocumentoId" integer NOT NULL REFERENCES public.tipos_documento ("Id") ON DELETE CASCADE,
    "Codigo" character varying(80) NOT NULL,
    "Nombre" character varying(150) NOT NULL,
    "Descripcion" character varying(500) NOT NULL,
    "Activa" boolean NOT NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_reglas_validacion_TipoDocumentoId_Codigo"
    ON public.reglas_validacion ("TipoDocumentoId", "Codigo");

CREATE TABLE IF NOT EXISTS public.validaciones (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    "TipoDocumentoId" integer NULL REFERENCES public.tipos_documento ("Id") ON DELETE SET NULL,
    "CodigoTipoDocumento" character varying(64) NOT NULL,
    "EsValido" boolean NOT NULL,
    "TotalErrores" integer NOT NULL,
    "TotalAdvertencias" integer NOT NULL DEFAULT 0,
    "NivelRiesgo" character varying(20) NOT NULL DEFAULT 'Low',
    "PuntajeRiesgo" integer NOT NULL DEFAULT 0,
    "CorrelationId" character varying(64) NOT NULL,
    "FechaValidacionUtc" timestamp with time zone NOT NULL
);
ALTER TABLE public.validaciones ADD COLUMN IF NOT EXISTS "TotalAdvertencias" integer NOT NULL DEFAULT 0;
ALTER TABLE public.validaciones ADD COLUMN IF NOT EXISTS "NivelRiesgo" character varying(20) NOT NULL DEFAULT 'Low';
ALTER TABLE public.validaciones ADD COLUMN IF NOT EXISTS "PuntajeRiesgo" integer NOT NULL DEFAULT 0;
CREATE INDEX IF NOT EXISTS "IX_validaciones_FechaValidacionUtc" ON public.validaciones ("FechaValidacionUtc");
CREATE INDEX IF NOT EXISTS "IX_validaciones_CorrelationId" ON public.validaciones ("CorrelationId");

CREATE TABLE IF NOT EXISTS public.detalles_error (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    "ValidacionId" integer NOT NULL REFERENCES public.validaciones ("Id") ON DELETE CASCADE,
    "Campo" character varying(100) NOT NULL,
    "CodigoRegla" character varying(80) NOT NULL,
    "Severidad" character varying(20) NOT NULL DEFAULT 'Error',
    "Mensaje" character varying(500) NOT NULL
);
ALTER TABLE public.detalles_error ADD COLUMN IF NOT EXISTS "Severidad" character varying(20) NOT NULL DEFAULT 'Error';
CREATE INDEX IF NOT EXISTS "IX_detalles_error_ValidacionId" ON public.detalles_error ("ValidacionId");

CREATE TABLE IF NOT EXISTS public.huellas_documentales (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    "ValidacionId" integer NOT NULL REFERENCES public.validaciones ("Id") ON DELETE CASCADE,
    "CodigoTipoDocumento" character varying(64) NOT NULL,
    "TipoHuella" character varying(40) NOT NULL,
    "ValorHash" character varying(64) NOT NULL,
    "ValorPHashBits" bigint NULL,
    "FechaRegistroUtc" timestamp with time zone NOT NULL
);
CREATE INDEX IF NOT EXISTS "IX_huellas_documentales_TipoHuella_ValorHash"
    ON public.huellas_documentales ("TipoHuella", "ValorHash");
CREATE INDEX IF NOT EXISTS "IX_huellas_documentales_TipoHuella_CodigoTipoDocumento"
    ON public.huellas_documentales ("TipoHuella", "CodigoTipoDocumento");

CREATE TABLE IF NOT EXISTS public.reportes_forenses (
    "Id" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    "ValidacionId" integer NOT NULL REFERENCES public.validaciones ("Id") ON DELETE CASCADE,
    "TipoMimeReal" character varying(100) NOT NULL,
    "TamanoBytes" bigint NOT NULL,
    "SoftwareDetectado" character varying(150) NULL,
    "QrDecodificado" boolean NOT NULL,
    "MrzDecodificado" boolean NOT NULL,
    "CruceCoincidente" boolean NULL
);
CREATE UNIQUE INDEX IF NOT EXISTS "IX_reportes_forenses_ValidacionId"
    ON public.reportes_forenses ("ValidacionId");
```

---

## 6. Matriz de Cumplimiento de Privacidad (Ley 81 de 2019)

| Dato o Archivo Recibido | ¿Se procesa en RAM? | ¿Se guarda en disco? | ¿Se guarda en PostgreSQL? | ¿Se registra en Logs? |
| :--- | :---: | :---: | :---: | :---: |
| Archivo PDF / JPG / PNG subido | Sí (`MemoryStream` descartable) | **No** | **No** | **No** |
| Cédula, nombre, fechas, RUC, montos, CUFE | Sí (transitorio) | **No** | **No** | **No** |
| Campos autocompletados (`extractedDocument`) | Sí (solo respuesta HTTP) | **No** | **No** | **No** |
| Huellas `HMAC-SHA256`, `SHA-256`, `pHash` | Sí | **No** | **Sí (`huellas_documentales`)** | **No** |
| Metadatos forenses (MIME, tamaño, software, QR/MRZ, riesgo) | Sí | **No** | **Sí (`reportes_forenses` / `validaciones`)** | **Sí (metadata segura)** |
