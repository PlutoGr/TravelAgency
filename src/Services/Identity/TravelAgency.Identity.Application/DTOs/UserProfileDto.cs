namespace TravelAgency.Identity.Application.DTOs;

public sealed record UserProfileDto(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    string? Phone,
    string Role,
    DateTime CreatedAt,
    string? AvatarUrl = null,
    IReadOnlyList<string>? Rights = null);
