using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace CoachHoopsAI.Api.Authorization
{
    // Authenticates "Authorization: OwnerKey <key>" against the configured owners
    // (OwnerAccess). Only owner endpoints ask for this scheme; every other endpoint is
    // unchanged. A missing, malformed or unknown key is an unauthenticated request, which
    // the owner policy answers with 401.
    public sealed class OwnerKeyAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> schemeOptions,
        ILoggerFactory logger,
        UrlEncoder encoder,
        IOptionsMonitor<OwnerAccessOptions> owners)
        : AuthenticationHandler<AuthenticationSchemeOptions>(schemeOptions, logger, encoder)
    {
        private const string Prefix = OwnerAccess.Scheme + " ";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = Request.Headers.Authorization.ToString();
            if (!header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(AuthenticateResult.NoResult());

            var name = OwnerKeyVerifier.FindOwner(owners.CurrentValue, header[Prefix.Length..].Trim());
            if (name is null)
                return Task.FromResult(AuthenticateResult.Fail("The owner key is not recognised."));

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, name), new Claim(ClaimTypes.Role, OwnerAccess.Role)],
                OwnerAccess.Scheme);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), OwnerAccess.Scheme)));
        }

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            Response.Headers.WWWAuthenticate = OwnerAccess.Scheme;
            return Task.CompletedTask;
        }
    }
}
