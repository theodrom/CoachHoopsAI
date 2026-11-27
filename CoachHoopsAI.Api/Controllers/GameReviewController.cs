using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    // M4C: read-only review of a game - its checkpoint timeline and the comparison of
    // any two checkpoints. All numbers are computed by the Domain GameReviewCalculator,
    // so every client gets the same results. Nothing is stored.
    [ApiController]
    [Route("api/game-sessions/{sessionId:guid}/review")]
    public class GameReviewController(IGameReviewService reviewService) : ControllerBase
    {
        [HttpGet]
        public async Task<ActionResult<GameReviewResponse>> Get(Guid sessionId)
        {
            var review = await reviewService.GetAsync(sessionId);
            if (review == null) return NotFound();
            return Ok(review.ToResponse());
        }

        // The two checkpoints can be given in either order; the result is in game order.
        [HttpGet("comparison")]
        public async Task<ActionResult<CheckpointComparisonResponse>> Compare(
            Guid sessionId,
            [FromQuery] Guid? first,
            [FromQuery] Guid? second)
        {
            var failures = new List<ValidationFailure>();
            if (first is null || first == Guid.Empty)
                failures.Add(new ValidationFailure("first", "'first' must be a checkpoint id."));
            if (second is null || second == Guid.Empty)
                failures.Add(new ValidationFailure("second", "'second' must be a checkpoint id."));
            if (failures.Count > 0)
                return ValidationFailure(new ValidationResult(failures));

            var result = await reviewService.CompareAsync(sessionId, first!.Value, second!.Value);
            return result.Status switch
            {
                CheckpointComparisonStatus.Compared => Ok(result.Comparison!.ToResponse()),
                CheckpointComparisonStatus.SameCheckpoint => ValidationFailure(new ValidationResult(new[]
                {
                    new ValidationFailure("second", "Choose two different checkpoints to compare.")
                })),
                _ => NotFound()
            };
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
