using System.ComponentModel.DataAnnotations;

namespace Coeurva.Api.DTOs.Onboarding;

public record CreateInvitesRequest(IReadOnlyList<InviteItem> Invites);

public record InviteItem(
    [Required, EmailAddress, MaxLength(255)] string Email,
    [Required]                               string Role);
