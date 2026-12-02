using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    // Guided stretch review: saved drafts, one shared draft per game and checkpoint
    // pair (the two checkpoints in either order). Local handoff prototype: drafts have
    // no author and no approval status. The evidence a draft is saved with is derived
    // here from the stored data, never accepted from the client.
    [ApiController]
    [Route("api/game-sessions/{sessionId:guid}/stretch-reviews")]
    public class StretchReviewsController(
        IStretchReviewService stretchReviews,
        IValidator<StretchReviewSaveRequest> validator) : ControllerBase
    {
        // The game's saved drafts, most recently saved first, each with how its saved
        // evidence relates to the data now.
        [HttpGet]
        public async Task<ActionResult<List<StretchReviewListItemResponse>>> List(Guid sessionId)
        {
            var items = await stretchReviews.ListAsync(sessionId);
            if (items == null) return NotFound();
            return Ok(items.Select(i => i.ToResponse()).ToList());
        }

        // The pair's saved draft (null if none) and the evidence the data gives now. A
        // saved draft is returned even when one of its checkpoints no longer exists.
        [HttpGet("pair")]
        public async Task<ActionResult<StretchReviewPairResponse>> GetPair(
            Guid sessionId, [FromQuery] Guid? first, [FromQuery] Guid? second)
        {
            if (PairFailure(first, second) is { } invalid)
                return invalid;

            var result = await stretchReviews.GetPairAsync(sessionId, first!.Value, second!.Value);
            return result.Status switch
            {
                StretchReviewPairStatus.Found => Ok(result.ToResponse(first.Value, second.Value)),
                StretchReviewPairStatus.SameCheckpoint => SameCheckpointFailure(),
                _ => NotFound()
            };
        }

        // Saves the pair's draft: 201 for the first version, 200 for a new version or a
        // retry of an applied save. 409 (nothing written) with a "reason":
        //   DraftConflict      - another save committed after expectedVersion; currentDraft
        //   EvidenceChanged    - the data no longer gives the reviewed evidence; currentEvidence
        //   CheckpointMissing  - a checkpoint of the pair is gone; missingCheckpointIds
        //   OperationIdReused  - the operationId wrote a different save; currentDraft
        [HttpPut("pair")]
        public async Task<ActionResult<StretchReviewDraftResponse>> Save(
            Guid sessionId, [FromQuery] Guid? first, [FromQuery] Guid? second, [FromBody] StretchReviewSaveRequest request)
        {
            if (PairFailure(first, second) is { } invalid)
                return invalid;

            var results = await validator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var save = new StretchReviewSave(
                request.OperationId!.Value,
                request.ExpectedVersion,
                request.ReviewedEvidenceFingerprint!,
                request.Answers!.ToDomain());
            var result = await stretchReviews.SaveAsync(sessionId, first!.Value, second!.Value, save);

            switch (result.Status)
            {
                case StretchReviewSaveStatus.Created:
                    return Created(
                        $"/api/game-sessions/{sessionId}/stretch-reviews/pair?first={result.Draft!.Pair.FirstCheckpointId}&second={result.Draft.Pair.SecondCheckpointId}",
                        result.Draft.ToResponse());

                case StretchReviewSaveStatus.Updated:
                case StretchReviewSaveStatus.AlreadySaved:
                    return Ok(result.Draft!.ToResponse());

                case StretchReviewSaveStatus.DraftConflict:
                    return SaveConflict("DraftConflict",
                        "This stretch review was saved by someone else after you opened it.",
                        "Nothing was saved. currentDraft is the saved version; to replace it, save again naming its version.",
                        result);

                case StretchReviewSaveStatus.EvidenceChanged:
                    return SaveConflict("EvidenceChanged",
                        "The recorded data for this stretch changed after your preview.",
                        "Nothing was saved. currentEvidence is what the data gives now; review it and save again with its fingerprint.",
                        result);

                case StretchReviewSaveStatus.CheckpointMissing:
                    return SaveConflict("CheckpointMissing",
                        "A checkpoint of this stretch no longer exists.",
                        "Nothing was saved. The pair can no longer be compared, so the draft cannot be refreshed for it.",
                        result);

                case StretchReviewSaveStatus.OperationIdReused:
                    return SaveConflict("OperationIdReused",
                        "This operation id was already used for a different save.",
                        "Nothing was saved. Use a new operationId for a new save; repeat an operationId only to retry the same save.",
                        result);

                case StretchReviewSaveStatus.SameCheckpoint:
                    return SameCheckpointFailure();

                default:
                    return NotFound();
            }
        }

        private ActionResult SaveConflict(string reason, string title, string detail, StretchReviewSaveResult result)
        {
            var problem = new ProblemDetails
            {
                Title = title,
                Detail = detail,
                Status = StatusCodes.Status409Conflict,
                Instance = HttpContext?.Request?.Path.Value
            };
            problem.Extensions["reason"] = reason;
            problem.Extensions["currentDraft"] = result.Draft?.ToResponse();
            problem.Extensions["currentEvidence"] = result.Current?.ToResponse();
            problem.Extensions["missingCheckpointIds"] = result.Current?.MissingCheckpointIds.ToList() ?? new List<Guid>();
            return Conflict(problem);
        }

        private ActionResult? PairFailure(Guid? first, Guid? second)
        {
            var failures = new List<ValidationFailure>();
            if (first is null || first == Guid.Empty)
                failures.Add(new ValidationFailure("first", "'first' must be a checkpoint id."));
            if (second is null || second == Guid.Empty)
                failures.Add(new ValidationFailure("second", "'second' must be a checkpoint id."));
            return failures.Count > 0 ? ValidationFailure(new ValidationResult(failures)) : null;
        }

        private ActionResult SameCheckpointFailure() =>
            ValidationFailure(new ValidationResult(new[]
            {
                new ValidationFailure("second", "Choose two different checkpoints for a stretch.")
            }));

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
