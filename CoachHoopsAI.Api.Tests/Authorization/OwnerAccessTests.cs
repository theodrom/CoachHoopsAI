using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using CoachHoopsAI.Api.Authorization;
using CoachHoopsAI.Api.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CoachHoopsAI.Api.Tests.Authorization;

// Owner access: the key check, the authentication handler on a bare HttpContext, and the
// owner policy being required by every owner endpoint (and by nothing else).
public class OwnerAccessTests
{
    private const string OwnerKey = "k3y-for-tests-only-0123456789abcdefghij";

    private static OwnerAccessOptions Owners(params (string Name, string Key)[] owners) => new()
    {
        Owners = owners.Select(o => new OwnerEntry { Name = o.Name, KeySha256 = OwnerAccess.HashKey(o.Key) }).ToList()
    };

    [Fact]
    public void Verifier_FindsTheOwnerOfAConfiguredKey_AndAcceptsALowerCaseHash()
    {
        var options = Owners(("Owner A", OwnerKey));
        options.Owners.Add(new OwnerEntry { Name = "Owner B", KeySha256 = OwnerAccess.HashKey(OwnerKey + "-b").ToLowerInvariant() });

        Assert.Equal("Owner A", OwnerKeyVerifier.FindOwner(options, OwnerKey));
        Assert.Equal("Owner B", OwnerKeyVerifier.FindOwner(options, OwnerKey + "-b"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short-key")]
    [InlineData(OwnerKey + "x")]
    public void Verifier_RefusesAMissingShortOrUnknownKey(string? presented)
    {
        Assert.Null(OwnerKeyVerifier.FindOwner(Owners(("Owner A", OwnerKey)), presented));
    }

    [Fact]
    public void Verifier_WithNoOwnersConfigured_RefusesEveryKey()
    {
        Assert.Null(OwnerKeyVerifier.FindOwner(new OwnerAccessOptions(), OwnerKey));
    }

    [Fact]
    public void Verifier_SkipsMalformedOrNamelessEntries()
    {
        var options = new OwnerAccessOptions
        {
            Owners =
            [
                new OwnerEntry { Name = "Bad hash", KeySha256 = "not-hex" },
                new OwnerEntry { Name = " ", KeySha256 = OwnerAccess.HashKey(OwnerKey) }
            ]
        };
        Assert.Null(OwnerKeyVerifier.FindOwner(options, OwnerKey));
    }

    private static async Task<AuthenticateResult> AuthenticateAsync(string? authorizationHeader, OwnerAccessOptions owners)
    {
        var context = new DefaultHttpContext();
        if (authorizationHeader is not null)
            context.Request.Headers.Authorization = authorizationHeader;

        var handler = new OwnerKeyAuthenticationHandler(
            new StaticMonitor<AuthenticationSchemeOptions>(new AuthenticationSchemeOptions()),
            NullLoggerFactory.Instance,
            UrlEncoder.Default,
            new StaticMonitor<OwnerAccessOptions>(owners));
        await handler.InitializeAsync(
            new AuthenticationScheme(OwnerAccess.Scheme, null, typeof(OwnerKeyAuthenticationHandler)), context);
        return await handler.AuthenticateAsync();
    }

    [Fact]
    public async Task Handler_AuthenticatesARecognisedKey_AsAnOwner()
    {
        var result = await AuthenticateAsync($"OwnerKey {OwnerKey}", Owners(("Owner A", OwnerKey)));

        Assert.True(result.Succeeded);
        Assert.Equal("Owner A", result.Principal!.FindFirstValue(ClaimTypes.Name));
        Assert.True(result.Principal.IsInRole(OwnerAccess.Role));
    }

    [Fact]
    public async Task Handler_FailsAnUnknownKey_AndIgnoresOtherSchemesOrNoHeader()
    {
        var owners = Owners(("Owner A", OwnerKey));

        Assert.False((await AuthenticateAsync($"OwnerKey {OwnerKey}-wrong", owners)).Succeeded);
        Assert.True((await AuthenticateAsync($"Bearer {OwnerKey}", owners)).None);
        Assert.True((await AuthenticateAsync(null, owners)).None);
    }

    [Fact]
    public async Task Handler_WithNoOwnersConfigured_AuthenticatesNobody()
    {
        Assert.False((await AuthenticateAsync($"OwnerKey {OwnerKey}", new OwnerAccessOptions())).Succeeded);
    }

    [Fact]
    public async Task Handler_ChallengeIs401_NamingTheScheme()
    {
        var context = new DefaultHttpContext();
        var handler = new OwnerKeyAuthenticationHandler(
            new StaticMonitor<AuthenticationSchemeOptions>(new AuthenticationSchemeOptions()),
            NullLoggerFactory.Instance, UrlEncoder.Default, new StaticMonitor<OwnerAccessOptions>(new OwnerAccessOptions()));
        await handler.InitializeAsync(new AuthenticationScheme(OwnerAccess.Scheme, null, typeof(OwnerKeyAuthenticationHandler)), context);

        await handler.ChallengeAsync(null);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        Assert.Equal(OwnerAccess.Scheme, context.Response.Headers.WWWAuthenticate.ToString());
    }

    [Theory]
    [InlineData(typeof(OwnerController))]
    [InlineData(typeof(OwnerCompetitionFeedsController))]
    public void OwnerControllers_RequireTheOwnerPolicy_AndNoActionOptsOut(Type controller)
    {
        var authorize = controller.GetCustomAttributes<AuthorizeAttribute>().ToList();
        Assert.Contains(authorize, a => a.Policy == OwnerAccess.Policy);

        var actions = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.NotEmpty(actions);
        Assert.All(actions, a => Assert.Empty(a.GetCustomAttributes<AllowAnonymousAttribute>()));
    }

    [Fact]
    public void NoOtherController_UsesTheOwnerPolicy_SoExistingEndpointsAreUnchanged()
    {
        var others = typeof(OwnerController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .Where(t => t != typeof(OwnerController) && t != typeof(OwnerCompetitionFeedsController));

        Assert.All(others, t => Assert.Empty(t.GetCustomAttributes<AuthorizeAttribute>()));
    }

    private sealed class StaticMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
