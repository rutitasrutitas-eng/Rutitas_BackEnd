using MongoDB.Driver;

namespace Rutitas.Infrastructure.Repositories;

// The binding and its receipt share an installation document. The revision
// predicate makes the update atomic even across different API instances.
internal sealed class MongoPushRegistrationCommitStore(IMongoDatabase database) : IPushRegistrationCommitStore
{
    private readonly IMongoCollection<PushCommitState> installations =
        database.GetCollection<PushCommitState>("push_p1_testing_installations")
            .WithReadConcern(ReadConcern.Majority)
            .WithWriteConcern(WriteConcern.WMajority);

    public async Task<PushCommitState?> ReadAsync(Guid installation, CancellationToken cancellationToken) =>
        await installations.Find(row => row.Id == installation.ToString("D"))
            .FirstOrDefaultAsync(cancellationToken);

    // Callers must re-read and re-evaluate the receipt and ownership after a
    // compare-and-swap miss, including duplicate-key insertion races.
    public async Task<bool> TryCommitAsync(Guid installation, long? expectedRevision,
        PushBinding? binding, PushReceipt[] receipts, CancellationToken cancellationToken)
    {
        var id = installation.ToString("D");
        var next = new PushCommitState(id, checked((expectedRevision ?? 0) + 1), binding, receipts);
        if (expectedRevision is null)
        {
            try
            {
                await installations.InsertOneAsync(next, cancellationToken: cancellationToken);
                return true;
            }
            catch (MongoWriteException ex) when (ex.WriteError.Category == ServerErrorCategory.DuplicateKey)
            {
                return false;
            }
        }

        var result = await installations.ReplaceOneAsync(
            row => row.Id == id && row.Revision == expectedRevision.Value, next,
            cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }

}
