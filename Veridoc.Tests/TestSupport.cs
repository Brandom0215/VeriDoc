using System.Buffers.Binary;
using System.Text;
using Microsoft.AspNetCore.Http;
using SkiaSharp;
using Veridoc.API.Data;
using Veridoc.API.Models;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace Veridoc.Tests;

/// <summary>
/// Almacén en memoria compartido para pruebas de duplicidad (<c>HMAC-SHA256</c>, <c>SHA-256</c>, <c>pHash</c>).
/// </summary>
internal sealed class InMemoryFingerprintStore : IDocumentFingerprintStore
{
    public List<HuellaDocumental> Records { get; } = new();

    public Task<bool> ExistsAsync(string tipoHuella, string valorHash, CancellationToken cancellationToken = default)
    {
        bool exists = Records.Any(r =>
            string.Equals(r.TipoHuella, tipoHuella, StringComparison.Ordinal) &&
            string.Equals(r.ValorHash, valorHash, StringComparison.Ordinal));
        return Task.FromResult(exists);
    }

    public Task<IReadOnlyList<long>> GetPerceptualHashBitsAsync(string codigoTipoDocumento, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<long> hashes = Records
            .Where(r => r.TipoHuella == "IMAGE_PHASH" &&
                        string.Equals(r.CodigoTipoDocumento, codigoTipoDocumento, StringComparison.OrdinalIgnoreCase) &&
                        r.ValorPHashBits.HasValue)
            .Select(r => r.ValorPHashBits!.Value)
            .ToList();
        return Task.FromResult(hashes);
    }

    public Task SaveAsync(HuellaDocumental huella, CancellationToken cancellationToken = default)
    {
        Records.Add(huella);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Utilidades compartidas de prueba para generar archivos multipart, imágenes SkiaSharp, códigos QR y segmentos EXIF.
/// </summary>
internal static class TestSupport
{
    public static IFormFile CreateFormFile(byte[] bytes, string fileName, string contentType)
    {
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, bytes.Length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };
    }

    public static byte[] EncodeBitmap(SKBitmap bitmap, SKEncodedImageFormat format, int quality = 90)
    {
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(format, quality);
        return data.ToArray();
    }

    public static byte[] RenderQrPng(string payload, int size = 320)
    {
        using SKBitmap bitmap = RenderQrBitmap(payload, size);
        return EncodeBitmap(bitmap, SKEncodedImageFormat.Png, 100);
    }

    public static byte[] RenderQrJpeg(string payload, int size, out int width, out int height)
    {
        using SKBitmap bitmap = RenderQrBitmap(payload, size);
        width = bitmap.Width;
        height = bitmap.Height;
        return EncodeBitmap(bitmap, SKEncodedImageFormat.Jpeg, 95);
    }

    private static SKBitmap RenderQrBitmap(string payload, int size)
    {
        var writer = new QRCodeWriter();
        BitMatrix matrix = writer.encode(payload, BarcodeFormat.QR_CODE, size, size);

        var bitmap = new SKBitmap(matrix.Width, matrix.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = new SKColor[matrix.Width * matrix.Height];
        for (int y = 0; y < matrix.Height; y++)
        {
            int rowOffset = y * matrix.Width;
            for (int x = 0; x < matrix.Width; x++)
            {
                pixels[rowOffset + x] = matrix[x, y] ? SKColors.Black : SKColors.White;
            }
        }

        bitmap.Pixels = pixels;
        return bitmap;
    }

    /// <summary>
    /// Inserta un segmento estándar JPEG APP1 EXIF con el tag Software (0x0131) inmediatamente tras la cabecera SOI (FF D8).
    /// </summary>
    public static byte[] InjectExifSoftwareIntoJpeg(byte[] jpegBytes, string software)
    {
        byte[] ascii = Encoding.ASCII.GetBytes(software);
        uint count = (uint)(ascii.Length + 1);

        using var tiff = new MemoryStream();
        // Cabecera TIFF little-endian ("II", 42, offset IFD0 = 8)
        tiff.Write([0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00]);
        // IFD0 con 1 entrada: Tag 0x0131 (Software), Tipo 2 (ASCII)
        tiff.Write([0x01, 0x00]);
        Span<byte> entry = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16LittleEndian(entry[0..2], 0x0131);
        BinaryPrimitives.WriteUInt16LittleEndian(entry[2..4], 2);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[4..8], count);
        if (count <= 4)
        {
            entry[8..12].Clear();
            ascii.CopyTo(entry[8..]);
            tiff.Write(entry);
            tiff.Write([0x00, 0x00, 0x00, 0x00]);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..12], 26);
            tiff.Write(entry);
            tiff.Write([0x00, 0x00, 0x00, 0x00]);
            tiff.Write(ascii);
            tiff.WriteByte(0x00);
        }

        byte[] tiffBytes = tiff.ToArray();
        int app1PayloadLen = 2 + 6 + tiffBytes.Length;

        using var output = new MemoryStream(jpegBytes.Length + 2 + app1PayloadLen);
        output.Write(jpegBytes, 0, 2); // FF D8
        output.WriteByte(0xFF);
        output.WriteByte(0xE1);
        output.WriteByte((byte)((app1PayloadLen >> 8) & 0xFF));
        output.WriteByte((byte)(app1PayloadLen & 0xFF));
        output.Write("Exif\0\0"u8);
        output.Write(tiffBytes);
        output.Write(jpegBytes, 2, jpegBytes.Length - 2);
        return output.ToArray();
    }
}
