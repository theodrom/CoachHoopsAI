using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    // Post-game summary: one saved summary per game, written by the server from the
    // recorded checkpoints with fixed rules. No author and no approval status.
    [ApiController]
    [Route("api/game-sessions/{sessionId:guid}/summary")]
    public class GameSummariesController(
        IGameSummaryService summaries,
        IValidator<GameSummarySaveRequest> validator) : ControllerBase
    {
        // The saved summary (null if none), whether it is up to date with the data now,
        // what changed since it was saved, and the current verification of the
        // checkpoints it used.
        [HttpGet]
        public async Task<ActionResult<GameSummaryStateResponse>> Get(Guid sessionId)
        {
            var state = await summaries.GetAsync(sessionId);
            return state == null ? NotFound() : Ok(state.ToResponse());
        }

        // Creates (expectedVersion omitted) or refreshes the summary from the data now:
        // 201 for the first version; 200 for a new version, a retry of an applied save, or
        // a refresh with nothing to change ("Unchanged", nothing written). 409 (nothing
        // written) with a "reason":
        //   SummaryConflict       - another save committed after expectedVersion; currentSummary
        //   NoCheckpoints         - the game has no checkpoint to summarize
        //   EvidenceKeptChanging  - the recorded data changed during every attempt; try again
        [HttpPut]
        public async Task<ActionResult<GameSummarySaveResponse>> Save(Guid sessionId, [FromBody] GameSummarySaveRequest request)
        {
            var results = await validator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await summaries.SaveAsync(sessionId, request.OperationId!.Value, request.ExpectedVersion);
            switch (result.Status)
            {
                case GameSummarySaveStatus.Created:
                    return Created($"/api/game-sessions/{sessionId}/summary", Saved(result));

                case GameSummarySaveStatus.Updated:
                case GameSummarySaveStatus.AlreadySaved:
                case GameSummarySaveStatus.Unchanged:
                    return Ok(Saved(result));

                case GameSummarySaveStatus.SummaryConflict:
                    return SaveConflict("SummaryConflict",
                        "This summary was refreshed by someone else after you opened it.",
                        "Nothing was saved. currentSummary is the saved version; to refresh it, save again naming its version.",
                        result);

                case GameSummarySaveStatus.NoCheckpoints:
                    return SaveConflict("NoCheckpoints",
                        "This game has no recorded checkpoint.",
                        "Nothing was saved. Record a checkpoint first; a summary needs at least one.",
                        result);

                case GameSummarySaveStatus.EvidenceKeptChanging:
                    return SaveConflict("EvidenceKeptChanging",
                        "The recorded data kept changing while the summary was being saved.",
                        "Nothing was saved. Try again in a moment.",
                        result);

                default:
                    return NotFound();
            }
        }

        private static GameSummarySaveResponse Saved(GameSummarySaveResult result) => new()
        {
            Outcome = result.Status.ToString(),
            Summary = result.Summary!.ToResponse()
        };

        private ActionResult SaveConflict(string reason, string title, string detail, GameSummarySaveResult result)
        {
            var problem = new ProblemDetails
            {
                Title = title,
                Detail = detail,
                Status = StatusCodes.Status409Conflict,
                Instance = HttpContext?.Request?.Path.Value
            };
            problem.Extensions["reason"] = reason;
            problem.Extensions["currentSummary"] = result.Summary?.ToResponse();
            return Conflict(problem);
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
