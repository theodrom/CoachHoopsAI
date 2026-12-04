using CoachHoopsAI.Api.Authorization;
using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.CompetitionFeeds;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    // Competition feed mappings, for app owners only (401 without a recognised owner key).
    // Mappings hold identifiers; providers, endpoints and credentials are server
    // configuration. Nothing here contacts a provider.
    //
    // 409 responses carry a "reason":
    //   DuplicateMapping       - another mapping holds this provider competition and season;
    //                            existingMapping
    //   MappingConflict        - the mapping changed since expectedVersion; currentMapping
    //   ProviderNotConfigured  - enabling a mapping whose provider is not configured;
    //                            currentMapping
    [ApiController]
    [Route("api/owner/competition-feeds")]
    [Authorize(Policy = OwnerAccess.Policy)]
    public class OwnerCompetitionFeedsController(
        ICompetitionFeedMappingService service,
        IValidator<CompetitionFeedMappingRequest> mappingValidator,
        IValidator<CompetitionFeedEnabledRequest> enabledValidator,
        ICompetitionFeedPreviewService preview) : ControllerBase
    {
        [HttpGet("providers")]
        public ActionResult<IReadOnlyList<FeedProviderResponse>> Providers() =>
            Ok(service.Providers.Select(p => p.ToResponse()).ToList());

        [HttpGet]
        public async Task<ActionResult<IReadOnlyList<CompetitionFeedMappingResponse>>> List()
        {
            var providers = service.Providers;
            var mappings = await service.ListAsync();
            return Ok(mappings.Select(m => m.ToResponse(providers)).ToList());
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<CompetitionFeedMappingResponse>> Get(Guid id)
        {
            var mapping = await service.GetAsync(id);
            return mapping is null ? NotFound() : Ok(mapping.ToResponse(service.Providers));
        }

        // 201 Created; 200 when the same mapping already exists (a retried add).
        [HttpPost]
        public async Task<ActionResult<CompetitionFeedMappingResponse>> Create([FromBody] CompetitionFeedMappingRequest request)
        {
            var results = await mappingValidator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await service.CreateAsync(request.ToDetails(), request.Enabled);
            return result.Status switch
            {
                CompetitionFeedSaveStatus.Created =>
                    CreatedAtAction(nameof(Get), new { id = result.Mapping!.Id }, result.Mapping.ToResponse(service.Providers)),
                CompetitionFeedSaveStatus.Unchanged => Ok(result.Mapping!.ToResponse(service.Providers)),
                _ => Refused(result)
            };
        }

        // Replaces the details from the version the owner opened. Enabled is kept.
        [HttpPut("{id:guid}")]
        public async Task<ActionResult<CompetitionFeedMappingResponse>> Update(Guid id, [FromBody] CompetitionFeedMappingRequest request)
        {
            var results = await mappingValidator.ValidateAsync(request);
            if (request.ExpectedVersion is null)
                results.Errors.Add(new ValidationFailure(nameof(request.ExpectedVersion),
                    "'ExpectedVersion' must be provided: the version the owner opened."));
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await service.UpdateAsync(id, request.ToDetails(), request.ExpectedVersion!.Value);
            return result.Status is CompetitionFeedSaveStatus.Updated or CompetitionFeedSaveStatus.Unchanged
                ? Ok(result.Mapping!.ToResponse(service.Providers))
                : Refused(result);
        }

        // Switches the mapping on or off. Independent of the provider's connection status.
        [HttpPut("{id:guid}/enabled")]
        public async Task<ActionResult<CompetitionFeedMappingResponse>> SetEnabled(Guid id, [FromBody] CompetitionFeedEnabledRequest request)
        {
            var results = await enabledValidator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await service.SetEnabledAsync(id, request.Enabled!.Value, request.ExpectedVersion!.Value);
            if (result.Status is CompetitionFeedSaveStatus.Updated or CompetitionFeedSaveStatus.Unchanged)
                return Ok(result.Mapping!.ToResponse(service.Providers));

            if (result.Status == CompetitionFeedSaveStatus.ProviderNotConfigured)
                return Conflict409("ProviderNotConfigured", "The provider is not configured.",
                    "This mapping's provider is not in the server's configuration, so the mapping cannot be enabled. " +
                    "Edit it to choose a configured provider, or add the provider to the server's configuration.",
                    "currentMapping", result);

            return Refused(result);
        }

        // Read-only fixture preview: the provider's fixtures on one date (the provider's own
        // game date), for the mapping's competition. Nothing is stored.
        [HttpGet("{id:guid}/fixtures")]
        public async Task<ActionResult<FeedFixtureListResponse>> Fixtures(Guid id, [FromQuery] string? date, CancellationToken cancellationToken)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var day))
                return ValidationFailure(new ValidationResult(
                    [new ValidationFailure("Date", "'Date' is required, as YYYY-MM-DD.")]));

            var result = await preview.ListFixturesAsync(id, day, cancellationToken);
            return result.Status == FixturePreviewStatus.Ok
                ? Ok(new FeedFixtureListResponse
                {
                    Date = day,
                    RetrievedUtc = result.RetrievedUtc!.Value,
                    Fixtures = result.Value!.Select(f => f.ToResponse()).ToList()
                })
                : PreviewRefused(result.Status, result.RetryAfter);
        }

        // Read-only fixture preview: one fixture, polled by the owner page while it is open.
        [HttpGet("{id:guid}/fixtures/{fixtureId}")]
        public async Task<ActionResult<FeedFixturePreviewResponse>> Fixture(Guid id, string fixtureId, CancellationToken cancellationToken)
        {
            if (!CompetitionFeedRules.IsValidFixtureId(fixtureId))
                return ValidationFailure(new ValidationResult(
                    [new ValidationFailure("FixtureId", "'FixtureId' must be the provider's game id.")]));

            var result = await preview.GetFixtureAsync(id, fixtureId, cancellationToken);
            return result.Status == FixturePreviewStatus.Ok
                ? Ok(new FeedFixturePreviewResponse { RetrievedUtc = result.RetrievedUtc!.Value, Fixture = result.Value!.ToResponse() })
                : PreviewRefused(result.Status, result.RetryAfter);
        }

        // Every refusal is ProblemDetails with a "reason"; none carries a provider response,
        // a URL or a credential.
        private ActionResult PreviewRefused(FixturePreviewStatus status, TimeSpan? retryAfter)
        {
            switch (status)
            {
                case FixturePreviewStatus.MappingNotFound:
                    return NotFound();
                case FixturePreviewStatus.FixtureNotFound:
                    return PreviewProblem(StatusCodes.Status404NotFound, "FixtureNotFound",
                        "The provider has no such fixture.", "Check the date and choose the fixture again.");
                case FixturePreviewStatus.RateLimited:
                    var seconds = Math.Max(1, (int)Math.Ceiling((retryAfter ?? TimeSpan.FromSeconds(60)).TotalSeconds));
                    Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    var limited = PreviewProblem(StatusCodes.Status429TooManyRequests, "ProviderRateLimited",
                        "The provider's rate limit was reached.", $"No request is sent to the provider for {seconds} s.");
                    ((ProblemDetails)limited.Value!).Extensions["retryAfterSeconds"] = seconds;
                    return limited;
                case FixturePreviewStatus.ProviderRejectedKey:
                    return PreviewProblem(StatusCodes.Status502BadGateway, "ProviderRejectedKey",
                        "The provider refused the server's key.",
                        "The key configured on the server is invalid, or its plan has no access to this data.");
                case FixturePreviewStatus.ProviderUnavailable:
                    return PreviewProblem(StatusCodes.Status502BadGateway, "ProviderUnavailable",
                        "The provider did not give a usable answer.", "Try again shortly.");
                default:
                    var (reason, title, detail) = status switch
                    {
                        FixturePreviewStatus.ProviderNotConfigured => ("ProviderNotConfigured", "The provider is not configured.",
                            "This mapping's provider is not in the server's configuration."),
                        FixturePreviewStatus.NoIntegration => ("NoIntegration", "This provider has no integration.",
                            "The server has no integration code for this mapping's provider, so it cannot be previewed."),
                        FixturePreviewStatus.CredentialsMissing => ("CredentialsMissing", "The provider's key is not configured.",
                            "Add the provider's API key to the server's configuration (user secrets or environment)."),
                        _ => ("CompetitionNotSupported", "This competition is not supported by the provider's integration.",
                            "Check the mapping's provider competition id.")
                    };
                    return PreviewProblem(StatusCodes.Status409Conflict, reason, title, detail);
            }
        }

        private ObjectResult PreviewProblem(int status, string reason, string title, string detail)
        {
            var problem = new ProblemDetails { Title = title, Detail = detail, Status = status, Instance = HttpContext?.Request?.Path.Value };
            problem.Extensions["reason"] = reason;
            return new ObjectResult(problem) { StatusCode = status };
        }

        private ActionResult Refused(CompetitionFeedSaveResult result) => result.Status switch
        {
            CompetitionFeedSaveStatus.ProviderNotConfigured => ValidationFailure(new ValidationResult(
                [new ValidationFailure("ProviderId", "'ProviderId' must be the id of a provider configured on the server.")])),
            CompetitionFeedSaveStatus.DuplicateMapping => Conflict409("DuplicateMapping",
                "This provider competition is already mapped.",
                "Another mapping already uses this provider, external competition id and season. Edit that mapping instead.",
                "existingMapping", result),
            CompetitionFeedSaveStatus.VersionConflict => Conflict409("MappingConflict",
                "The mapping changed since you opened it.",
                "Nothing was saved. Review the current mapping and apply your change again if it is still needed.",
                "currentMapping", result),
            _ => NotFound()
        };

        private ObjectResult Conflict409(string reason, string title, string detail, string mappingKey, CompetitionFeedSaveResult result)
        {
            var problem = new ProblemDetails
            {
                Title = title,
                Detail = detail,
                Status = StatusCodes.Status409Conflict,
                Instance = HttpContext?.Request?.Path.Value
            };
            problem.Extensions["reason"] = reason;
            problem.Extensions[mappingKey] = result.Mapping?.ToResponse(service.Providers);
            return Conflict(problem);
        }

        // Same ValidationProblemDetails shape as the other controllers.
        private ActionResult ValidationFailure(ValidationResult results) =>
            ValidationProblem(new ValidationProblemDetails(FluentValidationExtensions.ToProblemDetailsErrors(results))
            {
                Title = "One or more validation errors occurred.",
                Status = StatusCodes.Status400BadRequest,
                Instance = HttpContext?.Request?.Path.Value
            });
    }
}
