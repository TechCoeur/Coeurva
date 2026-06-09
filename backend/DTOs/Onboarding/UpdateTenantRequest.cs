using System.ComponentModel.DataAnnotations;

namespace Coeurva.Api.DTOs.Onboarding;

public record UpdateTenantRequest(
    [Required, MaxLength(255)] string BusinessName,
    [MaxLength(100)]           string? BusinessType,
    [Required, MaxLength(10)]  string Currency,
    [Required, MaxLength(100)] string Timezone);
