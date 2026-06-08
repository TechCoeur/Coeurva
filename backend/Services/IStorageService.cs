using Coeurva.Api.DTOs.Storage;

namespace Coeurva.Api.Services;

public enum StorageBucket
{
    Avatars,
    Logos,
    Invoices,
    Receipts,
    Exports
}

public interface IStorageService
{
    Task<UploadResponse> UploadAsync(
        StorageBucket bucket,
        string path,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default);

    Task<SignedUrlResponse> GetSignedUrlAsync(
        StorageBucket bucket,
        string path,
        int expiresInSeconds = 3600);

    string GetPublicUrl(StorageBucket bucket, string path);

    Task DeleteAsync(StorageBucket bucket, string path);
}
