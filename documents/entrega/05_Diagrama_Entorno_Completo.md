# Diagrama de Entorno Completo — VeriDoc API (v2.0)

| Campo | Detalle |
| :--- | :--- |
| **Proyecto** | VeriDoc API — Plataforma RESTful de Validación Documental y Forense en RAM |
| **Versión** | 2.0 (Entrega Final) |
| **Institución / Curso** | `[Nombre de la Universidad]` — `[Nombre de la Asignatura]` |
| **Equipo** | Brandom Arcia, Luis `[Apellido]`, Anthony `[Apellido]` |
| **Fecha** | `[DD/MM/AAAA]` |

---

## 1. Propósito
Este documento detalla el **entorno completo operativo** de **VeriDoc v2.0** (desarrollo local, cliente modular en navegador, análisis binario/forense en RAM, persistencia cloud en Supabase e Integración Continua en GitHub Actions), así como la **topología objetivo para producción comercial en la nube**.

---

## 2. Diagrama de Entorno Completo Actual (v2.0 Operativo)

```mermaid
flowchart TB
    subgraph DevMachine ["Estación de Trabajo / Entorno Local (Windows + Visual Studio / .NET 10 SDK)"]
        subgraph BrowserEnv ["Navegador Web del Usuario / Evaluador"]
            DemoClient["Veridoc.DemoClient\n(HTML5 + CSS3 + JS Modular: config, feedback, api, ui, app)\nDrag & Drop <= 10 MB + Enlace seguro DGI"]
            SwaggerUI["Swagger UI\n(/swagger - OpenAPI v1)"]
        end

        subgraph LocalApiHost ["Servidor Kestrel Local (.NET 10 Runtime)"]
            Kestrel["Veridoc.API\nHTTP :5197 | HTTPS :7077\nJSON <= 64 KB | Multipart <= 10 MB en RAM"]
            InRamEngine["Motores en Memoria RAM\nForensics (MagicBytes, EICAR/ClamAV, PdfPig, ImageSharp, pHash)\nExtraction (ZXing QR, MRZ TD1, CrossCheck, PDF Nativo)"]
            LocalSecrets["appsettings.Development.json\n(Excluido en .gitignore)\nApiKey + FingerprintHmacKey + URI Supabase"]
            LocalTests["Veridoc.Tests (xUnit)\n102 pruebas automatizadas (558 ms Release)"]
        end

        ClamOptional["ClamAV Opcional (Docker)\nTCP :3310 INSTREAM\n(si MalwareScanning:Provider=ClamAv)"]
    end

    subgraph GitHubCloud ["GitHub Cloud (Control de Versiones + CI)"]
        Repo["Repositorio GitHub\n(ramas: main, Brandon, Luis, anthony_dev)"]
        Actions["GitHub Actions Runner (ubuntu-latest)\ndotnet-ci.yml: restore -> build Release -> 102 tests"]
    end

    subgraph SupabaseCloud ["Supabase Cloud (Infraestructura de Datos Gestionada)"]
        Supavisor["Supavisor Transaction Pooler\nPuerto TCP 6543 (TLS / SSL Mode=Require)"]
        PgCloud[("PostgreSQL 16\nEsquema public: 6 tablas\nSin binarios ni PII (Ley 81)")]
    end

    DemoClient -->|"HTTP/HTTPS JSON o FormData + CORS + X-Api-Key"| Kestrel
    SwaggerUI -->|"HTTP/HTTPS + Authorize X-Api-Key"| Kestrel
    LocalSecrets -.->|"Carga secretos seguros"| Kestrel
    Kestrel --> InRamEngine
    InRamEngine -.->|"Opcional TCP 3310"| ClamOptional
    Kestrel -->|"EF Core 10 + Npgsql\nTCP/SSL :6543 (MaxAutoPrepare=0)"| Supavisor
    Supavisor --> PgCloud

    LocalTests -.->|"Valida reglas, forense, QR/MRZ, PDF y feedback"| Kestrel
    DevMachine -->|"git push / Pull Request"| Repo
    Repo -->|"Ejecuta CI automático"| Actions
```

---

## 3. Defensa en Profundidad por Fronteras (v2.0)

```mermaid
flowchart LR
    subgraph F1 ["Frontera 1: Cliente Modular"]
        C1["CSP + textContent anti-XSS\nFiltro UI <=10MB y firma inicial\nAbortController timeout + offline"]
    end

    subgraph F2 ["Frontera 2: Kestrel y Middlewares"]
        K1["AddServerHeader=false\n64 KB JSON | 10 MB Multipart\nRateLimiter 60/min + FixedTimeEquals\nSanitización X-Correlation-Id"]
    end

    subgraph F3 ["Frontera 3: Forense en RAM"]
        B1["Magic Bytes (%PDF, JPG, PNG)\nMalware Scanner (EICAR / ClamAV)\nPdfActiveContentInspector\nLímite 64 MP / 12,000 px"]
    end

    subgraph F4 ["Frontera 4: Dominio y Datos"]
        D1["Regex con timeout 250 ms\nCrossCheck QR/MRZ/CUFE\nHMAC-SHA256 + SHA-256 + pHash\nSupabase SSL Mode=Require"]
    end

    C1 --> K1 --> B1 --> D1
```

---

## 4. Inventario de Componentes, Puertos y Secretos

| Componente | Ubicación | Puerto / Protocolo | Gestión de Seguridad y Secretos |
| :--- | :--- | :--- | :--- |
| **`Veridoc.DemoClient`** | Navegador web (`index.html` + `js/`) | HTTP/HTTPS hacia `:5197` / `:7077` | Meta CSP (`img-src 'self' blob: data:`, `script-src 'self'`), `textContent` anti-XSS y enlace DGI restringido a `https://dgi-fep.mef.gob.pa`. |
| **`Veridoc.API`** | Kestrel local (.NET 10) | `http://localhost:5197`, `https://localhost:7077` | Secretos fuera de Git (`Authentication:ApiKey`, `Security:FingerprintHmacKey`, `ConnectionStrings:PostgreSqlConnection`). |
| **Escáner de Malware** | En proceso (`EicarDemo`) o contenedor (`ClamAV`) | Memoria RAM / TCP `3310` (`INSTREAM`) | Ejecuta antes de invocar `PdfPig` o `ImageSharp`; modo `FailClosed` configurable en `appsettings.json`. |
| **Supabase PostgreSQL 16** | Nube gestionada (Supabase / AWS) | TCP `6543` (Supavisor) con `SSL Mode=Require` | 6 tablas en `public`, consultas parametrizadas EF Core, cero PII y cero archivos binarios. |
| **GitHub Actions CI** | Runner efímero `ubuntu-latest` | HTTPS (GitHub) | Compila en `Release` y ejecuta las **102 pruebas xUnit** en cada `push` / `pull_request` sin requerir secretos de BD. |

---

## 5. Entorno Objetivo para Producción Comercial (Escalamiento Cloud)

```mermaid
flowchart TB
    subgraph ClientsProd ["Clientes Comerciales B2B (PYMES, Fintechs, ERPs, Bancos)"]
        ExtClients["Sistemas Clientes vía REST"]
        AdminPortal["Portal Multi-Tenant\n(API Keys, cuotas y métricas)"]
    end

    subgraph EdgeLayer ["Capa Perimetral (Cloudflare / Azure Front Door)"]
        WAF["WAF + DDoS + TLS 1.3 + DNS"]
    end

    subgraph ComputeCloud ["Nube de Cómputo (Azure Container Apps)"]
        LB["Balanceador HTTPS + ForwardedHeaders"]
        Pod1["Veridoc.API Réplica 1 (.NET 10 Docker)"]
        Pod2["Veridoc.API Réplica 2 (.NET 10 Docker)"]
        PodN["Veridoc.API Réplica N (Autoescalado)"]
    end

    subgraph SecurityAndExt ["Servicios Administrados y Puertos Externos"]
        Redis[("Redis Distribuido\nRate Limit + Caché Catálogo")]
        ClamProd["ClamAV Sidecar / Clúster\nEscaneo malware real TCP 3310"]
        OcrCloud["OCR Cloud (Azure Doc Intelligence)\nvía IOcrExtractionProvider"]
        PacDgi["PAC Autorizado DGI\nvía IDgiVerificationClient"]
        SupaProd[("Supabase Pro / Azure PostgreSQL\n6+ tablas + Backups + Read Replica")]
        VaultObs["Key Vault + OpenTelemetry / Application Insights"]
    end

    ExtClients & AdminPortal -->|"HTTPS TLS 1.3"| WAF --> LB
    LB --> Pod1 & Pod2 & PodN
    Pod1 & Pod2 & PodN --> Redis & SupaProd & ClamProd
    Pod1 & Pod2 & PodN -.-> OcrCloud & PacDgi & VaultObs
```
