namespace Rutitas.Application.Interfaces;

public sealed record ValidatedImage(
    ReadOnlyMemory<byte> Content,
    string ContentType,
    int Width,
    int Height);

public enum ImageValidationFailure
{
    InvalidContent = 1,
    TooLarge = 2,
    UnsupportedFormat = 3,
    Busy = 4
}

public sealed class ImageContentValidationException
    : Exception
{
    public ImageContentValidationException(
        ImageValidationFailure failure)
        : base("Image content validation failed.")
    {
        Failure = failure;
    }

    public ImageValidationFailure Failure { get; }
}

public interface IImageContentValidator
{
    ValidatedImage Validate(
        ReadOnlyMemory<byte> content,
        string contentType,
        CancellationToken cancellationToken = default);
}
