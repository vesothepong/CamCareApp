namespace CamCare.Domain.Auth;

/// <summary>One role held by a user (a row of user_roles).</summary>
public sealed class UserRoleLink
{
    public Guid UserId { get; init; }

    public UserRole Role { get; init; }
}
