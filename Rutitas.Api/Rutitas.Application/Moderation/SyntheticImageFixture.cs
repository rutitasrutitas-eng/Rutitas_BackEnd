namespace Rutitas.Application.Moderation;

/// <summary>
/// Artificial PNG fixture for isolated Testing only.
/// Not a semantic image classification rule.
/// </summary>
public static class SyntheticImageFixture
{
    private const string ApprovedPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAFElEQVR4nGMUdq9mwAaYsIoOWgkAq14A5e4HdQwAAAAASUVORK5CYII=";

    public static byte[] CreateApprovedPng()
    {
        return Convert.FromBase64String(
            ApprovedPngBase64);
    }

    public static bool IsExactApprovedFixture(
        ReadOnlySpan<byte> content,
        string contentType)
    {
        return contentType == "image/png" &&
            content.SequenceEqual(CreateApprovedPng());
    }
}
