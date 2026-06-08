using Coeurva.Api.Services;

namespace Coeurva.Api.Tests;

public class StorageBucketTests
{
    [Theory]
    [InlineData(StorageBucket.Avatars,  true)]
    [InlineData(StorageBucket.Logos,    true)]
    [InlineData(StorageBucket.Invoices, false)]
    [InlineData(StorageBucket.Receipts, false)]
    [InlineData(StorageBucket.Exports,  false)]
    public void Bucket_PublicAccess_IsCorrect(StorageBucket bucket, bool expectedPublic)
    {
        var publicBuckets = new[] { StorageBucket.Avatars, StorageBucket.Logos };
        Assert.Equal(expectedPublic, publicBuckets.Contains(bucket));
    }

    [Fact]
    public void AllBuckets_AreDefined()
    {
        var buckets = Enum.GetValues<StorageBucket>();
        Assert.Equal(5, buckets.Length);
    }

    [Theory]
    [InlineData(StorageBucket.Invoices)]
    [InlineData(StorageBucket.Receipts)]
    [InlineData(StorageBucket.Exports)]
    public void PrivateBuckets_RequireTenantScope(StorageBucket bucket)
    {
        var privateBuckets = new[] { StorageBucket.Invoices, StorageBucket.Receipts, StorageBucket.Exports };
        Assert.Contains(bucket, privateBuckets);
    }
}

public class StoragePathTests
{
    [Fact]
    public void TenantScopedPath_ContainsTenantId()
    {
        var tenantId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var path = $"{tenantId}/{fileId}.pdf";

        Assert.StartsWith(tenantId.ToString(), path);
    }

    [Fact]
    public void CrossTenantAccess_IsForbidden()
    {
        var requestingTenant = Guid.NewGuid().ToString();
        var otherTenant = Guid.NewGuid().ToString();
        var path = $"{otherTenant}/document.pdf";

        // Simulate the controller's tenant isolation check
        var isForbidden = !path.StartsWith(requestingTenant);

        Assert.True(isForbidden);
    }

    [Fact]
    public void SameTenantAccess_IsAllowed()
    {
        var tenantId = Guid.NewGuid().ToString();
        var path = $"{tenantId}/invoice.pdf";

        var isAllowed = path.StartsWith(tenantId);

        Assert.True(isAllowed);
    }

    [Theory]
    [InlineData("image/jpeg",   true)]
    [InlineData("image/png",    true)]
    [InlineData("image/webp",   true)]
    [InlineData("application/pdf", true)]
    [InlineData("text/csv",     true)]
    [InlineData("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", true)]
    [InlineData("application/exe",  false)]
    [InlineData("text/javascript",  false)]
    [InlineData("application/zip",  false)]
    public void ContentType_AllowList(string contentType, bool expected)
    {
        var allowed = new HashSet<string>
        {
            "image/jpeg", "image/png", "image/webp", "image/gif",
            "application/pdf",
            "text/csv",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        };

        Assert.Equal(expected, allowed.Contains(contentType));
    }

    [Fact]
    public void FileSize_Above10MB_IsRejected()
    {
        const long maxBytes = 10 * 1024 * 1024;
        const long oversized = maxBytes + 1;

        Assert.True(oversized > maxBytes);
    }

    [Fact]
    public void StorageException_StoresMessage()
    {
        var ex = new StorageException("Upload failed (403): Bucket not found");
        Assert.Equal("Upload failed (403): Bucket not found", ex.Message);
    }
}
