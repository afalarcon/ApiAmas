using Amas.Domain.Core;

namespace Amas.Application.Abstractions;

public interface ICombinationRepository
{
    Task<IReadOnlyList<CombinationOption>> ListAsync(string kind, bool publicOnly, string? packagingType, int skip, int take, CancellationToken cancellationToken);
    Task<CombinationOption?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> ProductConfiguredAsync(Guid productId, Guid? excludingId, CancellationToken cancellationToken);
    Task AddAsync(CombinationOption option, CancellationToken cancellationToken);
    void Remove(CombinationOption option);
    // False indicates a concurrent update or a unique-product conflict, not a successful save.
    Task<bool> SaveAsync(CancellationToken cancellationToken);
}
