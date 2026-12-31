using Amas.Application.Abstractions;
using Amas.Domain.Core;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Amas.Infrastructure.Persistence.Repositories;

public sealed class CombinationRepository(AmasDbContext db) : ICombinationRepository
{
    public async Task<IReadOnlyList<CombinationOption>> ListAsync(string kind, bool publicOnly, string? packagingType, int skip, int take, CancellationToken ct)
    {
        var query = db.CombinationOptions.AsNoTracking().Include(x => x.Product).Include(x => x.Images).Where(x => x.Kind == kind);
        if (publicOnly) query = query.Where(x => x.IsActive && (x.Kind != "product" || (x.Product != null && x.Product.IsActive)) && (x.VisualMode == "icon" || x.ImageUrl != null));
        if (packagingType is not null) query = query.Where(x => x.PackagingType == packagingType);
        return await query.OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Skip(skip).Take(take).ToListAsync(ct);
    }

    public Task<CombinationOption?> GetAsync(Guid id, CancellationToken ct) => db.CombinationOptions.Include(x => x.Product).Include(x => x.Images).SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<bool> ProductConfiguredAsync(Guid productId, Guid? excludingId, CancellationToken ct) => db.CombinationOptions.AnyAsync(x => x.ProductId == productId && (!excludingId.HasValue || x.Id != excludingId), ct);
    public async Task AddAsync(CombinationOption option, CancellationToken ct) => await db.CombinationOptions.AddAsync(option, ct);
    public void Remove(CombinationOption option) => db.CombinationOptions.Remove(option);
    public async Task<bool> SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }) { return false; }
    }
}
