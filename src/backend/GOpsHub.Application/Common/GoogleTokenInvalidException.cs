namespace GOpsHub.Application.Common;

/// <summary>
/// Google rejected the stored refresh token (OAuth error "invalid_grant"): it was revoked, or it expired
/// (7 days for OAuth apps left in "Testing" publishing status). Only a fresh interactive sign-in fixes it.
/// </summary>
public class GoogleTokenInvalidException : InvalidOperationException
{
    public GoogleTokenInvalidException(string message) : base(message)
    {
    }
}
