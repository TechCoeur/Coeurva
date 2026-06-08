namespace Coeurva.Api.DTOs.Storage;

public record UploadResponse(
    string Bucket,
    string Path,
    string FileName,
    long SizeBytes,
    string ContentType,
    string? PublicUrl
);
