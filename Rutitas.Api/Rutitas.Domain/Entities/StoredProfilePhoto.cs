namespace Rutitas.Domain.Entities;

public sealed record StoredProfilePhoto(string PhotoId, DateTime UpdatedAtUtc, string ContentType, int SizeBytes);
