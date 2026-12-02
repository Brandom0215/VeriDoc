namespace Veridoc.API.Forensics;

/// <summary>
/// Validador de firmas binarias reales (Magic Bytes) para evitar suplantación de extensiones
/// antes de invocar parsers de imágenes o documentos PDF (ADR-007).
/// </summary>
public static class MagicBytesValidator
{
    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Inspecciona los primeros bytes de un archivo en memoria para determinar su tipo MIME real permitido.
    /// </summary>
    /// <param name="data">Contenido binario del archivo.</param>
    /// <param name="mimeType">Tipo MIME real detectado (<c>application/pdf</c>, <c>image/jpeg</c> o <c>image/png</c>).</param>
    /// <returns><c>true</c> si la firma binaria coincide con un formato permitido; de lo contrario, <c>false</c>.</returns>
    public static bool TryDetectMimeType(ReadOnlySpan<byte> data, out string? mimeType)
    {
        if (data.Length >= PdfSignature.Length && data[..PdfSignature.Length].SequenceEqual(PdfSignature))
        {
            mimeType = "application/pdf";
            return true;
        }

        if (data.Length >= JpegSignature.Length && data[..JpegSignature.Length].SequenceEqual(JpegSignature))
        {
            mimeType = "image/jpeg";
            return true;
        }

        if (data.Length >= PngSignature.Length && data[..PngSignature.Length].SequenceEqual(PngSignature))
        {
            mimeType = "image/png";
            return true;
        }

        mimeType = null;
        return false;
    }
}
