using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    // Staff review: coaches' own observations about a game. Append-only - there is no
    // PUT or DELETE, so differing observations stay side by side.
    [ApiController]
    [Route("api/game-sessions/{sessionId:guid}/observations")]
    public class GameObservationsController(
        IGameObservationService observationService,
        IValidator<GameObservationRequest> validator) : ControllerBase
    {
        // Oldest first.
        [HttpGet]
        public async Task<ActionResult<List<GameObservationResponse>>> List(Guid sessionId)
        {
            var observations = await observationService.ListAsync(sessionId);
            if (observations == null) return NotFound();
            return Ok(observations.Select(o => o.ToResponse()).ToList());
        }

        // 201 for a new observation; 200 with the original when this operationId was
        // already stored with the same content (a safe retry); 409 with
        // existingObservation when the operationId was used for different content.
        [HttpPost]
        public async Task<ActionResult<GameObservationResponse>> Add(Guid sessionId, [FromBody] GameObservationRequest request)
        {
            var results = await validator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await observationService.AddAsync(sessionId, request.OperationId!.Value, request.AuthorName!, request.Text!);
            switch (result.Status)
            {
                case ObservationAddStatus.Added:
                    // No single-observation GET: the observation is listed by the collection.
                    return Created($"/api/game-sessions/{sessionId}/observations", result.Observation!.ToResponse());

                case ObservationAddStatus.AlreadyAdded:
                    return Ok(result.Observation!.ToResponse());

                case ObservationAddStatus.OperationIdReused:
                    var problem = new ProblemDetails
                    {
                        Title = "This operation id was already used for a different observation.",
                        Detail = "Nothing was saved. Use a new operationId for a new observation; repeat an operationId only to retry the same submission.",
                        Status = StatusCodes.Status409Conflict,
                        Instance = HttpContext?.Request?.Path.Value
                    };
                    problem.Extensions["existingObservation"] = result.Observation!.ToResponse();
                    return Conflict(problem);

                default:
                    return NotFound();
            }
        }

        // Same ValidationProblemDetails shape as GameAnalysisController.
        private ActionResult ValidationFailure(ValidationResult results) =>
            ValidationProblem(new ValidationProblemDetails(FluentValidationExtensions.ToProblemDetailsErrors(results))
            {
                Title = "One or more validation errors occurred.",
                Status = StatusCodes.Status400BadRequest,
                Instance = HttpContext?.Request?.Path.Value
            });
    }
}
