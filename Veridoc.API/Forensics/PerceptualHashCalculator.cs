using SkiaSharp;

namespace Veridoc.API.Forensics;

/// <summary>
/// Calculador determinista en RAM de huella perceptual de 64 bits (DCT pHash) sobre <see cref="SKBitmap"/>.
/// Detecta imágenes recomprimidas o ligeramente alteradas mediante distancia de Hamming sin depender de licencias propietarias.
/// </summary>
internal static class PerceptualHashCalculator
{
    private const int DctSize = 32;
    private const int LowFreqSize = 8;

    private static readonly double[,] CosineTable = BuildCosineTable();

    /// <summary>Calcula el hash perceptual DCT de 64 bits de una imagen decodificada en memoria.</summary>
    public static ulong Compute64BitHash(SKBitmap source)
    {
        var info = new SKImageInfo(DctSize, DctSize, SKColorType.Bgra8888, SKAlphaType.Premul);
        using SKBitmap resized = source.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            ?? throw new InvalidOperationException("No fue posible redimensionar la imagen para calcular pHash.");

        double[,] gray = new double[DctSize, DctSize];
        SKColor[] pixels = resized.Pixels;
        for (int y = 0; y < DctSize; y++)
        {
            int rowOffset = y * DctSize;
            for (int x = 0; x < DctSize; x++)
            {
                SKColor c = pixels[rowOffset + x];
                gray[y, x] = (0.299 * c.Red) + (0.587 * c.Green) + (0.114 * c.Blue);
            }
        }

        // DCT-II separable 2D: primero filas, luego solo las primeras 8 columnas de baja frecuencia
        double[,] temp = new double[DctSize, LowFreqSize];
        for (int y = 0; y < DctSize; y++)
        {
            for (int u = 0; u < LowFreqSize; u++)
            {
                double sum = 0;
                for (int x = 0; x < DctSize; x++)
                {
                    sum += gray[y, x] * CosineTable[x, u];
                }
                temp[y, u] = sum;
            }
        }

        double[] lowFreq = new double[LowFreqSize * LowFreqSize];
        int idx = 0;
        for (int v = 0; v < LowFreqSize; v++)
        {
            for (int u = 0; u < LowFreqSize; u++)
            {
                double sum = 0;
                for (int y = 0; y < DctSize; y++)
                {
                    sum += temp[y, u] * CosineTable[y, v];
                }
                lowFreq[idx++] = sum;
            }
        }

        // Excluir componente DC (índice 0) para tolerar variaciones leves de brillo/compresión
        double[] sorted = new double[lowFreq.Length - 1];
        Array.Copy(lowFreq, 1, sorted, 0, sorted.Length);
        Array.Sort(sorted);
        double median = sorted[sorted.Length / 2];

        ulong hash = 0;
        for (int i = 0; i < lowFreq.Length; i++)
        {
            if (lowFreq[i] > median)
            {
                hash |= 1UL << i;
            }
        }

        return hash;
    }

    private static double[,] BuildCosineTable()
    {
        var table = new double[DctSize, LowFreqSize];
        for (int x = 0; x < DctSize; x++)
        {
            for (int u = 0; u < LowFreqSize; u++)
            {
                table[x, u] = Math.Cos(((2 * x) + 1) * u * Math.PI / (2.0 * DctSize));
            }
        }

        return table;
    }
}
