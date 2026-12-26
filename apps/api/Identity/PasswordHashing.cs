using Microsoft.AspNetCore.Identity;

namespace Bdaey.Api.Identity;

/// <summary>
/// Passwords are hashed with the framework's own PasswordHasher&lt;User&gt; (the
/// ASP.NET Core Identity V3 format), so the stored hashes stay portable to Identity
/// later and no new package is needed: it is part of the ASP.NET Core shared framework.
///
/// Hashing is the slow part of a login on purpose. It is what makes a stolen hash
/// expensive, and it is also what makes a failed login take the same time whether or
/// not the email exists.
/// </summary>
public static class PasswordHashing
{
    private static readonly User TimingUser = new()
    {
        Email = "timing@invalid",
        PasswordHash = string.Empty,
        Role = Roles.Cashier,
    };

    private static readonly Lazy<string> TimingHash =
        new(() => new PasswordHasher<User>().HashPassword(TimingUser, Guid.NewGuid().ToString("N")));

    /// <summary>
    /// Runs one verification for a request that must not reveal whether the account
    /// exists (unknown email, inactive user, locked account): the same work a real
    /// verification does, so the response time matches.
    /// </summary>
    public static void SpendVerificationTime(IPasswordHasher<User> hasher, string password) =>
        hasher.VerifyHashedPassword(TimingUser, TimingHash.Value, password);
}
