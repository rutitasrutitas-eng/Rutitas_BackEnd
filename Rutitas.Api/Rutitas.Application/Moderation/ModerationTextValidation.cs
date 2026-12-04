using System.Text;

namespace Rutitas.Application.Moderation;

public static class ModerationTextValidation
{
    public const int MaxCharacters = 2000;

    public static bool IsValid(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) ||
            text.Length > MaxCharacters * 2)
        {
            return false;
        }

        try
        {
            // Reject malformed UTF-16 before counting scalars.
            _ = new UTF8Encoding(false, true)
                .GetByteCount(text);
        }
        catch (EncoderFallbackException)
        {
            return false;
        }

        var count = 0;

        foreach (var rune in text.EnumerateRunes())
        {
            if (++count > MaxCharacters)
            {
                return false;
            }
        }

        return count > 0;
    }
}
