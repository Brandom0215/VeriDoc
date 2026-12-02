# Guía de Pruebas — Seguridad de Archivos y Análisis Forense en RAM

Esta guía explica brevemente cómo probar de forma segura (sin archivos maliciosos reales) la verificación de seguridad y análisis forense implementada en `POST /api/validations/with-file`.

---

## 1. ¿Qué verifica el sistema al subir un PDF o imagen?

Todo archivo adjunto se procesa **100 % en memoria (`MemoryStream`)** sin escribir nunca en disco (cumpliendo la **Ley 81 de 2019**):

1. **Límites de tamaño y dimensiones:** Máximo `10 MB` por archivo y control previo de dimensiones en imágenes (`<= 12000 px`, `<= 64 MP`).
2. **Magic Bytes (`MagicBytesValidator`):** Valida la firma binaria real (`%PDF-`, JPEG `FF D8 FF`, PNG `89 50 4E 47`) antes de invocar cualquier parser; rechaza suplantaciones con `HTTP 415` (`UNSUPPORTED_FILE_SIGNATURE`).
3. **Escaneo de malware en RAM (`IMalwareScannerService`):** Se ejecuta antes de abrir el archivo con `PdfPig` o `ImageSharp`:
   - **`EicarDemo` (modo simulación por defecto):** Detecta en memoria la firma estándar inocua **EICAR** (`MALWARE_DETECTED`, `RiskScore = 100`, `High`), indicando `"EicarDemo (Simulated)"` en la respuesta.
   - **`ClamAv` (modo real opcional):** Conecta vía TCP `INSTREAM` al daemon `clamd` (`puerto 3310`), configurable en `Veridoc.API/appsettings.json` bajo `MalwareScanning`.
4. **Inspección estática de contenido activo PDF (`PdfActiveContentInspector`):** Analiza los diccionarios internos del PDF con `PdfPig` (sin falsos positivos en texto normal) para bloquear etiquetas activas riesgosas (`/JavaScript`, `/JS`, `/Launch`, `/OpenAction`, `/AA`, `/EmbeddedFile`, `/RichMedia`) con `SUSPICIOUS_PDF_ACTIVE_CONTENT`.
5. **Huellas y metadatos (`FileForensicsService`):** Calcula `SHA-256` (`DUPLICATE_EXACT_FILE`), `pHash` con distancia de Hamming $\le 5$ (`DUPLICATE_VISUAL_DOCUMENT`) y revisa metadatos `EXIF/XMP/PDF` para emitir alertas (`Warnings` + `RiskScore`).

---

## 2. Comando para Generar Archivos de Prueba Inocuos

Con `Veridoc.API` en ejecución (`dotnet run --project Veridoc.API`), ejecuta este comando en **PowerShell** para crear 5 PDFs de prueba inofensivos en tu carpeta temporal (`%TEMP%\veridoc-demo-files`):

```powershell
$dir = "$env:TEMP\veridoc-demo-files"
New-Item -ItemType Directory -Force -Path $dir | Out-Null

# 1. PDF falso (bytes ejecutables MZ -> HTTP 415 UNSUPPORTED_FILE_SIGNATURE)
[IO.File]::WriteAllBytes("$dir\1_pdf_falso.pdf", [Text.Encoding]::ASCII.GetBytes("MZ esto no es un pdf real"))

# 2. PDF con firma estándar inocua EICAR -> MALWARE_DETECTED (RiskScore 100 / High)
$eicar = 'X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*'
[IO.File]::WriteAllText("$dir\2_pdf_eicar_simulado.pdf", "%PDF-1.4`n% $eicar`n%%EOF", [Text.Encoding]::ASCII)

function New-TestPdf([string]$catalogExtra, [string]$producer) {
    $sb = [Text.StringBuilder]::new(); $offsets = @()
    [void]$sb.Append("%PDF-1.4`n")
    $offsets += [Text.Encoding]::ASCII.GetByteCount($sb.ToString()); [void]$sb.Append("1 0 obj`n<< /Type /Catalog /Pages 2 0 R $catalogExtra >>`nendobj`n")
    $offsets += [Text.Encoding]::ASCII.GetByteCount($sb.ToString()); [void]$sb.Append("2 0 obj`n<< /Type /Pages /Kids [3 0 R] /Count 1 >>`nendobj`n")
    $offsets += [Text.Encoding]::ASCII.GetByteCount($sb.ToString()); [void]$sb.Append("3 0 obj`n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>`nendobj`n")
    $offsets += [Text.Encoding]::ASCII.GetByteCount($sb.ToString()); [void]$sb.Append("4 0 obj`n<< /Producer ($producer) >>`nendobj`n")
    $xref = [Text.Encoding]::ASCII.GetByteCount($sb.ToString())
    [void]$sb.Append("xref`n0 5`n0000000000 65535 f `n")
    foreach ($o in $offsets) { [void]$sb.Append($o.ToString("D10") + " 00000 n `n") }
    [void]$sb.Append("trailer`n<< /Size 5 /Root 1 0 R /Info 4 0 R >>`nstartxref`n$xref`n%%EOF`n")
    return [Text.Encoding]::ASCII.GetBytes($sb.ToString())
}

# 3. PDF con /OpenAction y /JavaScript -> SUSPICIOUS_PDF_ACTIVE_CONTENT (RiskScore 100 / High)
[IO.File]::WriteAllBytes("$dir\3_pdf_con_javascript.pdf", (New-TestPdf "/OpenAction << /S /JavaScript /JS (app.alert('demo')) >>" "VeriDoc Demo"))

# 4. PDF procesado con iLovePDF -> Válido con alerta forense (RiskScore 35 / Medium)
[IO.File]::WriteAllBytes("$dir\4_pdf_ilovepdf_alerta.pdf", (New-TestPdf "" "iLovePDF"))

# 5. PDF limpio -> Aprobado (RiskScore 0 / Low)
[IO.File]::WriteAllBytes("$dir\5_pdf_limpio.pdf", (New-TestPdf "" "DGI Facturacion Electronica PA"))

explorer $dir
```

---

## 3. Cómo Probarlo en `Veridoc.DemoClient`

1. Abre `Veridoc.DemoClient/index.html` en tu navegador y asegúrate de tener configurada tu clave de acceso local en el icono de configuración y en `appsettings.Development.json`.
2. Selecciona **Factura Comercial** y en **Cargar ejemplo...** elige **`Factura válida (7%)`**.
3. Arrastra cada archivo generado y presiona **Validar documento**:
   - `1_pdf_falso.pdf` → Rechazado en recepción (`HTTP 415`, `UNSUPPORTED_FILE_SIGNATURE`).
   - `2_pdf_eicar_simulado.pdf` → Rechazado (`MALWARE_DETECTED`, `RiskScore: 100/100`, modo `EicarDemo (Simulated)`).
   - `3_pdf_con_javascript.pdf` → Rechazado (`SUSPICIOUS_PDF_ACTIVE_CONTENT`, `RiskScore: 100/100`).
   - `4_pdf_ilovepdf_alerta.pdf` → Válido con alerta forense (`RiskScore: 35/100`, `Medium`).
   - `5_pdf_limpio.pdf` → Aprobado (`RiskScore: 0/100`, `Low`).
