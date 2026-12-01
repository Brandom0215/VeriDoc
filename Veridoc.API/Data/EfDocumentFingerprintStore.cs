using Microsoft.EntityFrameworkCore;
using Veridoc.API.Models;

namespace Veridoc.API.Data;

/// <summary>
/// Implementación en Entity Framework Core / PostgreSQL de <see cref="IDocumentFingerprintStore"/>.
/// </summary>
public class EfDocumentFingerprintStore : IDocumentFingerprintStore
{
    private readonly VeridocDbContext _dbContext;

    /// <summary>
    /// Inicializa una nueva instancia de <see cref="EfDocumentFingerprintStore"/>.
    /// </summary>
    public EfDocumentFingerprintStore(VeridocDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<bool> ExistsAsync(string tipoHuella, string valorHash, CancellationToken cancellationToken = default)
    {
        return await _dbContext.HuellasDocumentales
            .AsNoTracking()
            .AnyAsync(h => h.TipoHuella == tipoHuella && h.ValorHash == valorHash, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<long>> GetPerceptualHashBitsAsync(string codigoTipoDocumento, CancellationToken cancellationToken = default)
    {
        return await _dbContext.HuellasDocumentales
            .AsNoTracking()
            .Where(h => h.TipoHuella == "IMAGE_PHASH" &&
                        h.CodigoTipoDocumento == codigoTipoDocumento &&
                        h.ValorPHashBits.HasValue)
            .Select(h => h.ValorPHashBits!.Value)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task SaveAsync(HuellaDocumental huella, CancellationToken cancellationToken = default)
    {
        _dbContext.HuellasDocumentales.Add(huella);
        return Task.CompletedTask;
    }
}
