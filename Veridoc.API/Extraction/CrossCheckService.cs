using System.Globalization;
using System.Text;
using System.Text.Json;
using Veridoc.API.DTOs;
using Veridoc.API.Validators;

namespace Veridoc.API.Extraction;

/// <summary>
/// Implementación determinista de <see cref="ICrossCheckService"/>.
/// Reporta <c>QR_DATA_MISMATCH</c> (factura), <c>IDENTITY_CROSSCHECK_MISMATCH</c> (cédula)
/// e <c>INVALID_MRZ_CHECKSUM</c> cuando detecta alteración visual o inconsistencia.
/// </summary>
public sealed class CrossCheckService : ICrossCheckService
{
    private const int MismatchRiskIncrement = 60;
    private const decimal AmountTolerance = 0.01m;

    private static readonly HashSet<string> NameConnectors = new(StringComparer.Ordinal)
    {
        "DE", "DEL", "LA", "LAS", "LOS", "Y"
    };

    /// <inheritdoc />
    public CrossCheckOutcome Evaluate(
        string documentType,
        JsonElement? declaredDocument,
        DocumentExtractionResult extraction)
    {
        if (string.Equals(documentType, "factura_comercial", StringComparison.OrdinalIgnoreCase))
        {
            return EvaluateInvoice(declaredDocument, extraction.InvoiceQr);
        }

        if (string.Equals(documentType, "cedula_identidad", StringComparison.OrdinalIgnoreCase))
        {
            return EvaluateIdentity(declaredDocument, extraction.IdentityBack);
        }

        return new CrossCheckOutcome();
    }

    private static CrossCheckOutcome EvaluateInvoice(JsonElement? declaredDocument, InvoiceQrData? qr)
    {
        if (qr is null)
        {
            return new CrossCheckOutcome();
        }

        var errors = new List<ValidationErrorDto>();

        if (!qr.IsOfficialDgiDomain)
        {
            errors.Add(new ValidationErrorDto
            {
                Field = "file.qr",
                Code = "INVALID_DGI_QR_DOMAIN",
                Message = $"El código QR de la factura no apunta por HTTPS al dominio oficial '{PanamaCufeValidator.OfficialDgiHost}'."
            });

            return new CrossCheckOutcome
            {
                CrossCheckMatched = false,
                Errors = errors,
                RiskScoreIncrement = MismatchRiskIncrement
            };
        }

        if (declaredDocument is null || declaredDocument.Value.ValueKind != JsonValueKind.Object)
        {
            return new CrossCheckOutcome();
        }

        JsonElement doc = declaredDocument.Value;
        int comparedFields = 0;

        // 1. CUFE declarado vs chFE del QR
        if (!string.IsNullOrWhiteSpace(qr.Cufe) &&
            JsonElementHelper.TryGetNonEmptyString(doc, "cufe", out string? declaredCufe, out _) &&
            !string.IsNullOrWhiteSpace(declaredCufe))
        {
            comparedFields++;
            if (!string.Equals(declaredCufe.Trim(), qr.Cufe, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(CreateQrMismatch("cufe", "El CUFE declarado no coincide con el parámetro chFE del código QR de la factura."));
            }
        }

        // 2. RUC emisor declarado vs RUC embebido en el QR/CUFE
        if (!string.IsNullOrWhiteSpace(qr.IssuerRucCompact) &&
            JsonElementHelper.TryGetNonEmptyString(doc, "rucEmisor", out string? declaredRuc, out _) &&
            !string.IsNullOrWhiteSpace(declaredRuc))
        {
            string declaredCompact = QrPayloadParser.NormalizeCompactAlphanumeric(declaredRuc);
            if (!string.IsNullOrEmpty(declaredCompact))
            {
                comparedFields++;
                if (!string.Equals(declaredCompact, qr.IssuerRucCompact, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add(CreateQrMismatch("rucEmisor", "El RUC del emisor declarado no coincide con el RUC contenido en el código QR/CUFE."));
                }
            }
        }

        // 3. Fecha de emisión declarada vs fecha del QR/CUFE
        if (qr.IssueDate.HasValue &&
            JsonElementHelper.TryGetNonEmptyString(doc, "fechaEmision", out string? declaredDateStr, out _) &&
            JsonElementHelper.TryParseIsoDate(declaredDateStr!, out DateOnly declaredDate))
        {
            comparedFields++;
            if (declaredDate != qr.IssueDate.Value)
            {
                errors.Add(CreateQrMismatch("fechaEmision", "La fecha de emisión declarada no coincide con la fecha registrada en el código QR/CUFE."));
            }
        }

        // 4. Número de factura declarado vs número fiscal del QR/CUFE
        if (!string.IsNullOrWhiteSpace(qr.InvoiceNumberDigits) &&
            JsonElementHelper.TryGetNonEmptyString(doc, "numeroFactura", out string? declaredInvoice, out _))
        {
            string declaredDigits = QrPayloadParser.ExtractSignificantDigits(declaredInvoice);
            if (!string.IsNullOrEmpty(declaredDigits))
            {
                comparedFields++;
                if (!string.Equals(declaredDigits, qr.InvoiceNumberDigits, StringComparison.Ordinal))
                {
                    errors.Add(CreateQrMismatch("numeroFactura", "El número de factura declarado no coincide con el número embebido en el código QR/CUFE."));
                }
            }
        }

        // 5. Total declarado vs total del QR (cuando viene en la URL del QR)
        if (qr.TotalAmount.HasValue &&
            JsonElementHelper.TryGetDecimal(doc, "total", out decimal declaredTotal, out _))
        {
            comparedFields++;
            if (Math.Abs(declaredTotal - qr.TotalAmount.Value) > AmountTolerance)
            {
                errors.Add(CreateQrMismatch("total", "El monto total declarado no coincide con el total codificado en el código QR."));
            }
        }

        if (errors.Count > 0)
        {
            return new CrossCheckOutcome
            {
                CrossCheckMatched = false,
                Errors = errors,
                RiskScoreIncrement = MismatchRiskIncrement
            };
        }

        return new CrossCheckOutcome
        {
            CrossCheckMatched = comparedFields > 0 ? true : null
        };
    }

    private static CrossCheckOutcome EvaluateIdentity(JsonElement? declaredDocument, IdentityBackData? back)
    {
        if (back is null)
        {
            return new CrossCheckOutcome();
        }

        var errors = new List<ValidationErrorDto>();
        int comparedFields = 0;

        // 1. Validar integridad matemática ICAO 9303 si hay MRZ TD1
        if (back.MrzData is { IsChecksumValid: false } invalidMrz)
        {
            errors.Add(new ValidationErrorDto
            {
                Field = "mrz",
                Code = "INVALID_MRZ_CHECKSUM",
                Message = $"Los dígitos de control ICAO 9303 de la zona MRZ son inválidos ({string.Join(", ", invalidMrz.FailedChecksums)})."
            });
        }

        if (declaredDocument is not null && declaredDocument.Value.ValueKind == JsonValueKind.Object)
        {
            JsonElement doc = declaredDocument.Value;

            // 2. Número de cédula (exacto tras normalización de ceros a la izquierda)
            if (!string.IsNullOrWhiteSpace(back.CedulaNormalized) &&
                JsonElementHelper.TryGetNonEmptyString(doc, "numeroCedula", out string? declaredCedula, out _) &&
                !string.IsNullOrWhiteSpace(declaredCedula))
            {
                comparedFields++;
                if (!CedulasMatch(declaredCedula, back.CedulaNormalized))
                {
                    errors.Add(CreateIdentityMismatch("numeroCedula", "El número de cédula declarado no coincide con el código QR/MRZ del reverso."));
                }
            }

            // 3. Fecha de nacimiento (exacta)
            if (back.BirthDate.HasValue &&
                JsonElementHelper.TryGetNonEmptyString(doc, "fechaNacimiento", out string? declaredBirthStr, out _) &&
                JsonElementHelper.TryParseIsoDate(declaredBirthStr!, out DateOnly declaredBirth))
            {
                comparedFields++;
                if (declaredBirth != back.BirthDate.Value)
                {
                    errors.Add(CreateIdentityMismatch("fechaNacimiento", "La fecha de nacimiento declarada no coincide con el reverso QR/MRZ."));
                }
            }

            // 4. Fecha de expiración (exacta)
            if (back.ExpiryDate.HasValue &&
                JsonElementHelper.TryGetNonEmptyString(doc, "fechaExpiracion", out string? declaredExpStr, out _) &&
                JsonElementHelper.TryParseIsoDate(declaredExpStr!, out DateOnly declaredExp))
            {
                comparedFields++;
                if (declaredExp != back.ExpiryDate.Value)
                {
                    errors.Add(CreateIdentityMismatch("fechaExpiracion", "La fecha de expiración declarada no coincide con el reverso QR/MRZ."));
                }
            }

            // 5. Nombre completo (o nombres + apellidos) sin tildes y con tolerancia controlada al truncamiento MRZ
            string? declaredName = ExtractDeclaredHolderName(doc, out string nameField);
            if (!string.IsNullOrWhiteSpace(back.FullName) && !string.IsNullOrWhiteSpace(declaredName))
            {
                comparedFields++;
                if (!NamesMatch(declaredName, back.FullName))
                {
                    errors.Add(CreateIdentityMismatch(nameField, "El nombre del titular declarado no coincide con el reverso QR/MRZ."));
                }
            }
        }

        if (errors.Count > 0)
        {
            return new CrossCheckOutcome
            {
                CrossCheckMatched = false,
                Errors = errors,
                RiskScoreIncrement = MismatchRiskIncrement
            };
        }

        return new CrossCheckOutcome
        {
            CrossCheckMatched = comparedFields > 0 ? true : null
        };
    }

    private static bool CedulasMatch(string declaredRaw, string backNormalized)
    {
        string declaredNorm = PanamanianCedulaNormalizer.Normalize(declaredRaw);
        if (string.Equals(declaredNorm, backNormalized, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Si el MRZ omitió guiones (p. ej. 88888888), comparar solo caracteres alfanuméricos sin ceros líderes
        if (!backNormalized.Contains('-'))
        {
            string declaredCompact = QrPayloadParser.NormalizeCompactAlphanumeric(declaredNorm);
            string backCompact = QrPayloadParser.NormalizeCompactAlphanumeric(backNormalized);
            return string.Equals(declaredCompact, backCompact, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static string? ExtractDeclaredHolderName(JsonElement doc, out string fieldName)
    {
        if (JsonElementHelper.TryGetNonEmptyString(doc, "nombreCompleto", out string? fullName, out _) &&
            !string.IsNullOrWhiteSpace(fullName))
        {
            fieldName = "nombreCompleto";
            return fullName;
        }

        JsonElementHelper.TryGetNonEmptyString(doc, "nombres", out string? nombres, out _);
        JsonElementHelper.TryGetNonEmptyString(doc, "apellidos", out string? apellidos, out _);
        string combined = $"{nombres} {apellidos}".Trim();

        fieldName = "nombres";
        return string.IsNullOrWhiteSpace(combined) ? null : combined;
    }

    private static bool NamesMatch(string declaredName, string backName)
    {
        List<string> declaredTokens = TokenizeNormalizedName(declaredName);
        List<string> backTokens = TokenizeNormalizedName(backName);

        if (declaredTokens.Count == 0 || backTokens.Count == 0)
        {
            return true;
        }

        int matchedBackTokens = 0;
        for (int i = 0; i < backTokens.Count; i++)
        {
            string backToken = backTokens[i];
            bool isLastBackToken = i == backTokens.Count - 1;

            bool matched = declaredTokens.Any(dt =>
                string.Equals(dt, backToken, StringComparison.Ordinal) ||
                // Permite truncamiento al final de la línea MRZ de 30 caracteres
                (isLastBackToken && backToken.Length >= 3 && dt.StartsWith(backToken, StringComparison.Ordinal)) ||
                // Tolerancia mínima a ruido OCR de 1 carácter en palabras largas
                (backToken.Length >= 5 && dt.Length >= 5 && LevenshteinDistance(dt, backToken) <= 1));

            if (matched)
            {
                matchedBackTokens++;
            }
        }

        // Todos los tokens del reverso deben existir en el nombre declarado
        if (matchedBackTokens != backTokens.Count)
        {
            return false;
        }

        int minExpectedCoverage = declaredTokens.Count >= 2 ? 2 : 1;
        return matchedBackTokens >= Math.Min(minExpectedCoverage, backTokens.Count);
    }

    private static List<string> TokenizeNormalizedName(string raw)
    {
        string decomposed = raw.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);

        foreach (char c in decomposed)
        {
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetter(c))
            {
                sb.Append(char.ToUpperInvariant(c));
            }
            else if (char.IsWhiteSpace(c) || c == '-')
            {
                sb.Append(' ');
            }
        }

        return sb.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2 && !NameConnectors.Contains(t))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static int LevenshteinDistance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1)
        {
            return 2;
        }

        Span<int> prev = stackalloc int[b.Length + 1];
        Span<int> curr = stackalloc int[b.Length + 1];

        for (int j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }

            curr.CopyTo(prev);
        }

        return prev[b.Length];
    }

    private static ValidationErrorDto CreateQrMismatch(string field, string message) =>
        new()
        {
            Field = field,
            Code = "QR_DATA_MISMATCH",
            Message = message
        };

    private static ValidationErrorDto CreateIdentityMismatch(string field, string message) =>
        new()
        {
            Field = field,
            Code = "IDENTITY_CROSSCHECK_MISMATCH",
            Message = message
        };
}
