namespace Coeurva.Api.DTOs.Settings;

public record ProfileResponse(
    string BusinessName,
    string? Tin,
    string? Address,
    string? Phone,
    string? Email,
    string DefaultCurrency,
    string? LogoUrl,
    string Timezone);
