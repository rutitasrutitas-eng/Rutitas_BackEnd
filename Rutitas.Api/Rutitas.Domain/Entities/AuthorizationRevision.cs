namespace Rutitas.Domain.Entities;

// Internal guard counter. It is not a session, claim, DTO, or permission.
// This model is exercised only by the isolated 01.9-A repository.
public readonly record struct AuthorizationRevision
{
    public long Value { get; }
    public AuthorizationRevision(long value)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        Value = value;
    }
    public AuthorizationRevision Next() => new(checked(Value + 1L));
}
