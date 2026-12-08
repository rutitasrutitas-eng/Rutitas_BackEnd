using Rutitas.Application.Interfaces;
using Rutitas.Domain.Entities;

namespace Rutitas.Infrastructure.Repositories;

// Product authorization adapter for recurring publication writes.
// It verifies only the facts this increment can ground: a live account and owner
// identity. Driver/vehicle eligibility, catalog provenance and verified public
// locations remain open product decisions (docs/decisiones-pendientes.md) and this
// adapter does not claim them.
public sealed class MongoPublicationAuthority(IUserRepository users) : IPublicationAuthority
{
    public async Task<bool> IsActiveAsync(string actorId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(actorId)) return false;
        var user = await users.GetByIdAsync(actorId, cancellationToken);
        return user is not null && user.Status == "active";
    }

    public Task<bool> CanViewAsync(string actorId, PublishedRoute publication,
        CancellationToken cancellationToken) =>
        Task.FromResult(publication.Status == "PUBLISHED");

    public async Task<bool> CanWriteAsync(string actorId, PublishedRoute proposed,
        CancellationToken cancellationToken) =>
        proposed.OwnerId == actorId && await IsActiveAsync(actorId, cancellationToken);
}
