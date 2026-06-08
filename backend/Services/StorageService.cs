using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Coeurva.Api.DTOs.Storage;

namespace Coeurva.Api.Services;

public class StorageService(HttpClient httpClient, IConfiguration configuration) : IStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private static readonly Dictionary<StorageBucket, (string Name, bool IsPublic)> BucketMeta = new()
    {
        [StorageBucket.Avatars]  = ("avatars",  true),
        [StorageBucket.Logos]    = ("logos",     true),
        [StorageBucket.Invoices] = ("invoices",  false),
        [StorageBucket.Receipts] = ("receipts",  false),
        [StorageBucket.Exports]  = ("exports",   false),
    };

    private string SupabaseUrl => configuration["SUPABASE_URL"]
        ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");

    private string ServiceRoleKey => configuration["SUPABASE_SERVICE_ROLE_KEY"]
        ?? throw new InvalidOperationException("SUPABASE_SERVICE_ROLE_KEY is not configured.");

    public async Task<UploadResponse> UploadAsync(
        StorageBucket bucket,
        string path,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        var (bucketName, isPublic) = BucketMeta[bucket];
        var url = $"{SupabaseUrl}/storage/v1/object/{bucketName}/{path}";

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        AddAuthHeaders(request);
        request.Content = new StreamContent(content);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);

        var response = await httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
            throw new StorageException($"Upload failed ({response.StatusCode}): {body}");

        var fileName = Path.GetFileName(path);
        var publicUrl = isPublic ? GetPublicUrl(bucket, path) : null;

        return new UploadResponse(bucketName, path, fileName, content.Length, contentType, publicUrl);
    }

    public async Task<SignedUrlResponse> GetSignedUrlAsync(
        StorageBucket bucket,
        string path,
        int expiresInSeconds = 3600)
    {
        var (bucketName, isPublic) = BucketMeta[bucket];

        if (isPublic)
        {
            // Public buckets don't need signed URLs
            return new SignedUrlResponse(GetPublicUrl(bucket, path), DateTime.UtcNow.AddYears(10));
        }

        var url = $"{SupabaseUrl}/storage/v1/object/sign/{bucketName}/{path}";
        var payload = JsonSerializer.Serialize(new { expiresIn = expiresInSeconds }, JsonOptions);

        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        AddAuthHeaders(request);
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        var response = await httpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            throw new StorageException($"Signed URL generation failed ({response.StatusCode}): {body}");

        var json = JsonSerializer.Deserialize<JsonElement>(body);
        var signedUrl = json.GetProperty("signedURL").GetString()!;

        // Supabase returns a relative path — prepend the storage base URL
        if (!signedUrl.StartsWith("http"))
            signedUrl = $"{SupabaseUrl}/storage/v1{signedUrl}";

        return new SignedUrlResponse(signedUrl, DateTime.UtcNow.AddSeconds(expiresInSeconds));
    }

    public string GetPublicUrl(StorageBucket bucket, string path)
    {
        var (bucketName, _) = BucketMeta[bucket];
        return $"{SupabaseUrl}/storage/v1/object/public/{bucketName}/{path}";
    }

    public async Task DeleteAsync(StorageBucket bucket, string path)
    {
        var (bucketName, _) = BucketMeta[bucket];
        var url = $"{SupabaseUrl}/storage/v1/object/{bucketName}/{path}";

        using var request = new HttpRequestMessage(HttpMethod.Delete, url);
        AddAuthHeaders(request);

        var response = await httpClient.SendAsync(request);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new StorageException($"Delete failed ({response.StatusCode}): {body}");
        }
    }

    private void AddAuthHeaders(HttpRequestMessage request)
    {
        request.Headers.Add("apikey", ServiceRoleKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ServiceRoleKey);
    }
}

public class StorageException(string message) : Exception(message);
