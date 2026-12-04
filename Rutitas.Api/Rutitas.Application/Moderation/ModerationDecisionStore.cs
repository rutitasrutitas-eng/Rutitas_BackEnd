namespace Rutitas.Application.Moderation;

/// <summary>
/// Bounded in-memory store for isolated synthetic tests.
/// Not durable and not a production publication mechanism.
/// </summary>
public sealed class ModerationDecisionStore
{
    private sealed record Entry(
        ModerationBinding Binding,
        DateTimeOffset ExpiresAtUtc, bool Consumed = false);

    private readonly object _sync = new();

    private readonly Dictionary<Guid, Entry> _entries = new();

    private readonly TimeProvider _clock;
    private readonly TimeSpan _lifetime;
    private readonly int _capacity;

    public ModerationDecisionStore(
        TimeProvider clock,
        TimeSpan lifetime,
        int capacity)
    {
        ArgumentNullException.ThrowIfNull(clock);

        if (lifetime <= TimeSpan.Zero ||
            lifetime > TimeSpan.FromMinutes(5))
        {
            throw new ArgumentOutOfRangeException(
                nameof(lifetime));
        }

        if (capacity is < 1 or > 10000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(capacity));
        }

        _clock = clock;
        _lifetime = lifetime;
        _capacity = capacity;
    }

    public bool TryRegister(
        ModerationResult result,
        ModerationBinding binding)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(binding);

        if (result.ModerationId == Guid.Empty ||
            result.Decision != ModerationDecision.Approved ||
            result.PolicyVersion != binding.PolicyVersion ||
            !binding.IsValid())
        {
            return false;
        }

        lock (_sync)
        {
            var now = _clock.GetUtcNow();

            RemoveExpired(now);

            if (result.EvaluatedAtUtc > now ||
                now - result.EvaluatedAtUtc >= _lifetime ||
                _entries.Count >= _capacity)
            {
                return false;
            }

            return _entries.TryAdd(
                result.ModerationId,
                new Entry(
                    binding,
                    result.EvaluatedAtUtc.Add(_lifetime)));
        }
    }

    /// <summary>
    /// Consumes an approved synthetic decision exactly once.
    /// This does not perform or authorize real publication.
    /// </summary>
    public bool TryConsume(
        Guid moderationId,
        ModerationBinding expectedBinding)
    {
        if (expectedBinding is null ||
            !expectedBinding.IsValid())
        {
            return false;
        }

        lock (_sync)
        {
            var now = _clock.GetUtcNow();

            RemoveExpired(now);

            if (!_entries.TryGetValue(
                    moderationId, out var entry) ||
                entry.Consumed || entry.Binding != expectedBinding)
            {
                return false;
            }

            _entries[moderationId] = entry with { Consumed = true };
            return true;
        }
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        var expired = _entries
            .Where(item => item.Value.ExpiresAtUtc <= now)
            .Select(item => item.Key)
            .ToArray();

        foreach (var id in expired)
        {
            _entries.Remove(id);
        }
    }
}
