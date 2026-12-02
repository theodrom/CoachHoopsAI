using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    // M4B: checkpoints of one game session. Scores and stats are always Home/Away.
    [ApiController]
    [Route("api/game-sessions/{sessionId:guid}/checkpoints")]
    public class GameCheckpointsController(
        IGameCheckpointService checkpointService,
        IValidator<CreateGameCheckpointRequest> createValidator,
        IValidator<CorrectGameCheckpointRequest> correctionValidator) : ControllerBase
    {
        // Game order: period, then clock remaining descending.
        [HttpGet]
        public async Task<ActionResult<List<GameCheckpointResponse>>> List(Guid sessionId)
        {
            var checkpoints = await checkpointService.ListAsync(sessionId);
            if (checkpoints == null) return NotFound();
            return Ok(checkpoints.Select(c => c.ToResponse()).ToList());
        }

        [HttpGet("{checkpointId:guid}")]
        public async Task<ActionResult<GameCheckpointResponse>> GetById(Guid sessionId, Guid checkpointId)
        {
            var checkpoint = await checkpointService.GetAsync(sessionId, checkpointId);
            if (checkpoint == null) return NotFound();
            return Ok(checkpoint.ToResponse());
        }

        // 201 for a new checkpoint; 200 with the existing checkpoint when an equal one
        // is already saved at that moment (a safe retry); 409 when a different one is.
        [HttpPost]
        public async Task<ActionResult<GameCheckpointResponse>> Save(Guid sessionId, [FromBody] CreateGameCheckpointRequest request)
        {
            var results = await createValidator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await checkpointService.SaveAsync(sessionId, request.ToCheckpointEntry(), request.ToSource());

            if (result.Status == CheckpointSaveStatus.Created)
            {
                var dto = result.Checkpoint!.ToResponse();
                return CreatedAtAction(nameof(GetById), new { sessionId, checkpointId = dto.Id }, dto);
            }

            return ToActionResult(result);
        }

        // Explicit correction: a full replacement of the entry (it may move the
        // checkpoint to another free moment). Source and CreatedUtc are kept. The
        // request names the revision it was made from; 409 with currentCheckpoint
        // when another correction has changed the checkpoint since.
        [HttpPut("{checkpointId:guid}")]
        public async Task<ActionResult<GameCheckpointResponse>> Correct(Guid sessionId, Guid checkpointId, [FromBody] CorrectGameCheckpointRequest request)
        {
            var results = await correctionValidator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await checkpointService.CorrectAsync(sessionId, checkpointId, request.Revision!.Value, request.ToCheckpointEntry());
            return ToActionResult(result);
        }

        private ActionResult ToActionResult(CheckpointSaveResult result) => result.Status switch
        {
            CheckpointSaveStatus.Created
                or CheckpointSaveStatus.AlreadySaved
                or CheckpointSaveStatus.Corrected
                or CheckpointSaveStatus.Unchanged => Ok(result.Checkpoint!.ToResponse()),

            CheckpointSaveStatus.SessionNotFound or CheckpointSaveStatus.CheckpointNotFound => NotFound(),

            CheckpointSaveStatus.InvalidTiming => ValidationFailure(new ValidationResult(new[]
            {
                new ValidationFailure(nameof(GameCheckpointRequest.Timing), result.Error)
            })),

            CheckpointSaveStatus.MomentOccupied => MomentOccupied(result),

            CheckpointSaveStatus.RevisionConflict => RevisionConflict(result),

            CheckpointSaveStatus.PeriodEndCaptureDisabled => ConflictProblem(
                "Period-end capture is turned off for this game.",
                "Turn period-end capture on in the game's settings, or save a manual checkpoint at 0:00."),

            _ => ConflictProblem(
                "The game format changed while saving.",
                "Review the checkpoint against the game's current format and save again.")
        };

        // Different data already holds this moment. The body carries the existing
        // checkpoint so a client can offer to edit it instead.
        private ActionResult MomentOccupied(CheckpointSaveResult result)
        {
            var existing = result.Checkpoint!.ToResponse();
            var problem = Problem409(
                "A checkpoint already exists at this moment.",
                $"Period {existing.Timing.CurrentPeriod} at {FormatClock(existing.Timing.ClockRemainingSeconds)} already has a " +
                "checkpoint with different data. Edit that checkpoint instead.");
            problem.Extensions["existingCheckpoint"] = existing;
            return Conflict(problem);
        }

        // Another correction changed the checkpoint after the coach opened it. The
        // body carries the current checkpoint so the coach can review it and decide
        // whether to reapply their edit (with the current revision).
        private ActionResult RevisionConflict(CheckpointSaveResult result)
        {
            var current = result.Checkpoint!.ToResponse();
            var problem = Problem409(
                "The checkpoint was changed after you opened it.",
                $"Another correction saved revision {current.Revision} first. Nothing was saved. Review the current data, " +
                "then reapply your correction to it or discard it.");
            problem.Extensions["currentCheckpoint"] = current;
            return Conflict(problem);
        }

        private ActionResult ConflictProblem(string title, string detail) => Conflict(Problem409(title, detail));

        private ProblemDetails Problem409(string title, string detail) => new()
        {
            Title = title,
            Detail = detail,
            Status = StatusCodes.Status409Conflict,
            Instance = HttpContext?.Request?.Path.Value
        };

        private static string FormatClock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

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
