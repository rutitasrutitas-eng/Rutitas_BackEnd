using Rutitas.Domain.Entities;

namespace Rutitas.Application.Interfaces;

// Isolated prototype port. No production adapter is registered in this increment.
// Implementations must provide a consistent snapshot and atomic compare-and-swap.
// Replace the snapshot method with a bounded, authorization-aware query for product use.
public interface IPublishedRouteRepository
{
    Task<IReadOnlyList<PublishedRoute>> SnapshotAsync(CancellationToken cancellationToken);
    Task<PublishedRoute?> FindAsync(string id, CancellationToken cancellationToken);
    Task<bool> TryInsertAsync(PublishedRoute publication, CancellationToken cancellationToken);
    Task<bool> TryReplaceAsync(PublishedRoute publication, string expectedOwnerId,
        long expectedVersion, CancellationToken cancellationToken);
}

// Only a server-side authority may implement this port. No client role/owner flags.
// Write verification covers active account, eligible driver and vehicle, authorized
// capacity, catalog and verified public locations. A later transactional adapter must
// recheck authority in the same unit as the write; this prototype cannot prove that.
public interface IPublicationAuthority
{
    Task<bool> IsActiveAsync(string actorId, CancellationToken cancellationToken);
    Task<bool> CanViewAsync(string actorId, PublishedRoute publication, CancellationToken cancellationToken);
    Task<bool> CanWriteAsync(string actorId, PublishedRoute proposed, CancellationToken cancellationToken);
}
