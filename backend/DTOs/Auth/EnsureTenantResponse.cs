namespace Coeurva.Api.DTOs.Auth;

public record EnsureTenantResponse(bool IsNew, Guid TenantId, bool OnboardingCompleted);
