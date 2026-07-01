namespace Coeurva.Api.Services;

public interface IPdfService
{
    Task<byte[]> GenerateInvoicePdfAsync(Guid invoiceId, Guid tenantId, CancellationToken cancellationToken = default);
}
