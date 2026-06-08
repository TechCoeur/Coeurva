namespace Coeurva.Api.DTOs.Storage;

public record SignedUrlResponse(
    string SignedUrl,
    DateTime ExpiresAt
);
