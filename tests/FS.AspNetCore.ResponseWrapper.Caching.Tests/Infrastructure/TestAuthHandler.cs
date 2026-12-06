using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;

/// <summary>
/// Authenticates the user named in <see cref="UserHeader"/>. The value <see cref="NoIdentifier"/> yields an
/// authenticated identity without any user identifier claim; <see cref="SubPrefix"/> and <see cref="NamePrefix"/>
/// yield a user identified only by that claim.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string UserHeader = "X-Test-User";
    public const string NoIdentifier = "<none>";

    /// <summary>Prefix for a user identified only by a <c>sub</c> claim.</summary>
    public const string SubPrefix = "sub:";

    /// <summary>Prefix for a user identified only by its name.</summary>
    public const string NamePrefix = "name:";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var user = Request.Headers[UserHeader].ToString();
        if (user.Length == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        Claim[] claims = user switch
        {
            NoIdentifier => [],
            _ when user.StartsWith(SubPrefix, StringComparison.Ordinal) => [new Claim("sub", user[SubPrefix.Length..])],
            _ when user.StartsWith(NamePrefix, StringComparison.Ordinal) => [new Claim(ClaimTypes.Name, user[NamePrefix.Length..])],
            _ => [new Claim(ClaimTypes.NameIdentifier, user), new Claim(ClaimTypes.Name, user)],
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
