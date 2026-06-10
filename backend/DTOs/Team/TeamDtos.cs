namespace Coeurva.Api.DTOs.Team;

public record CreateInvitationRequest(string Email, string Role);

public record InvitationResponse(
    Guid Id,
    Guid TenantId,
    string Email,
    string Role,
    string Status,
    Guid? InvitedBy,
    DateTime ExpiresAt,
    DateTime CreatedAt);

public record JoinDetailsResponse(
    string Email,
    string Role,
    string TenantName);

public record AcceptInvitationRequest(
    Guid Token,
    string Password,
    string? FullName);

public record TeamMemberResponse(
    Guid UserId,
    string Email,
    string FullName,
    string? AvatarUrl,
    string Role,
    DateTime JoinedAt);
