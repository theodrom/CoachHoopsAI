using CoachHoopsAI.Api.Authorization;
using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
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
        IValidator<CompetitionFeedEnabledRequest> enabledValidator) : ControllerBase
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
