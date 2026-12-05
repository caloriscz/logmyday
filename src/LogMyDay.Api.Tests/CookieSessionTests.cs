using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LogMyDay.Api.Authentication;
using LogMyDay.Domain.Entities;

namespace LogMyDay.Api.Tests;

/// <summary>Which sign-in cookies an account accepts: its password and its security stamp decide.</summary>
public class CookieSessionTests
{
    [Fact]
    public void ASignIn_IsCurrent_UntilTheStampChanges()
    {
        var user = new User { Email = "user@test.com", PasswordHash = "hash" };
        var signIn = CookieSession.Create(user);
        Assert.True(CookieSession.IsCurrent(signIn, user));

        user.SecurityStamp = "new";

        Assert.False(CookieSession.IsCurrent(signIn, user));
        Assert.True(CookieSession.IsCurrent(CookieSession.Create(user), user));
    }

    [Fact]
    public void ANewPassword_EndsTheSignIn_WithAStampToo()
    {
        var user = new User { Email = "user@test.com", PasswordHash = "hash", SecurityStamp = "stamp" };
        var signIn = CookieSession.Create(user);

        user.PasswordHash = "other hash";

        Assert.False(CookieSession.IsCurrent(signIn, user));
    }

    [Fact]
    public void ASignInFromBeforeTheStamp_StaysValid_UntilTheFirstLogout()
    {
        // Until the stamp existed, the cookie held a hash of the password hash alone.
        var user = new User { Email = "user@test.com", PasswordHash = "hash" };
        var before = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(CookieSession.StampClaimType, Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("hash"))))
        }, CookieSession.AuthenticationScheme));

        Assert.True(CookieSession.IsCurrent(before, user));

        user.SecurityStamp = "after the logout";

        Assert.False(CookieSession.IsCurrent(before, user));
    }
}
