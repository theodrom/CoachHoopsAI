using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;
using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    [ApiController]
    [Route("api/game-sessions")]
    public class GameSessionsController(
        IGameSessionService gameSessionService,
        IValidator<GameSessionRequest> validator) : ControllerBase
    {
        [HttpPost]
        public async Task<ActionResult<GameSessionResponse>> Create([FromBody] GameSessionRequest request)
        {
            var results = await validator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var session = await gameSessionService.CreateAsync(request.ToGameSessionDetails());
            var dto = session.ToResponse();

            return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
        }

        [HttpGet("{id:guid}")]
        public async Task<ActionResult<GameSessionResponse>> GetById(Guid id)
        {
            var session = await gameSessionService.GetAsync(id);
            if (session == null) return NotFound();
            return Ok(session.ToResponse());
        }

        [HttpGet]
        public async Task<ActionResult<PagedResult<GameSessionResponse>>> List(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 20)
        {
            var result = await gameSessionService.ListAsync(page, pageSize);

            return Ok(new PagedResult<GameSessionResponse>
            {
                Page = result.Page,
                PageSize = result.PageSize,
                Total = result.Total,
                Items = result.Items.Select(s => s.ToResponse()).ToList()
            });
        }

        // Full replacement of the session's details. The Id (from the route) and
        // CreatedUtc never change. Once the game has checkpoints, changing the
        // format's time structure is rejected with 409 (M4B).
        [HttpPut("{id:guid}")]
        public async Task<ActionResult<GameSessionResponse>> Update(Guid id, [FromBody] GameSessionRequest request)
        {
            var results = await validator.ValidateAsync(request);
            if (!results.IsValid)
                return ValidationFailure(results);

            var result = await gameSessionService.UpdateAsync(id, request.ToGameSessionDetails());
            return result.Status switch
            {
                GameSessionUpdateStatus.Updated => Ok(result.Session!.ToResponse()),
                GameSessionUpdateStatus.FormatLocked => Conflict(new ProblemDetails
                {
                    Title = "The game format is locked.",
                    Detail = "This game has checkpoints, so its regulation periods, period length, and overtime " +
                             "length can no longer change. Every other detail, including the format name, can still be edited.",
                    Status = StatusCodes.Status409Conflict,
                    Instance = HttpContext?.Request?.Path.Value
                }),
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
