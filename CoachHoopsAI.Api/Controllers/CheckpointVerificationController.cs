using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    // Staff review: a staff member verifies the recorded data of one checkpoint
    // revision. This is separate from "Confirm period end" (a checkpoint's PeriodEnd
    // Source), which is how a checkpoint was captured, not whether staff checked it.
    [ApiController]
    [Route("api/game-sessions/{sessionId:guid}/checkpoints/{checkpointId:guid}/verification")]
    public class CheckpointVerificationController(
        IGameCheckpointService checkpointService,
        IValidator<CheckpointVerificationRequest> validator) : ControllerBase
    {
        // 200 with the checkpoint (also when that revision was already verified);
        // 409 with the current checkpoint when it was corrected after the given
        // revision - nothing is verified then, and the new data must be checked.
        [HttpPut]
        public async Task<ActionResult<GameCheckpointResponse>> Verify(
            Guid sessionId, Guid checkpointId, [FromBody] CheckpointVerificationRequest request)
        {
            var results = await validator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await checkpointService.VerifyAsync(sessionId, checkpointId, request.Revision!.Value);
            return result.Status switch
            {
                CheckpointVerifyStatus.Verified or CheckpointVerifyStatus.AlreadyVerified => Ok(result.Checkpoint!.ToResponse()),
                CheckpointVerifyStatus.RevisionChanged => RevisionChanged(result, request.Revision.Value),
                _ => NotFound()
            };
        }

        private ActionResult RevisionChanged(CheckpointVerifyResult result, int requestedRevision)
        {
            var current = result.Checkpoint!.ToResponse();
            var problem = new ProblemDetails
            {
                Title = "The checkpoint changed after it was loaded.",
                Detail = $"Revision {requestedRevision} is no longer current - the checkpoint was corrected and is now at " +
                         $"revision {current.Revision}. Nothing was verified. Check the current data and verify it.",
                Status = StatusCodes.Status409Conflict,
                Instance = HttpContext?.Request?.Path.Value
            };
            problem.Extensions["currentCheckpoint"] = current;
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
