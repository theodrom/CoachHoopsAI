using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Domain.GameSummaries;
using FluentValidation;

namespace CoachHoopsAI.Api.Validators
{
    public class GameSummarySaveRequestValidator : AbstractValidator<GameSummarySaveRequest>
    {
        public GameSummarySaveRequestValidator()
        {
            RuleFor(x => x.OperationId)
                .Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("'OperationId' must be provided: a client-generated id for this save, reused only when retrying it.")
                .NotEqual(Guid.Empty).WithMessage("'OperationId' must not be an empty GUID.");

            RuleFor(x => x.ExpectedVersion)
                .GreaterThanOrEqualTo(GameSummary.FirstVersion)
                .When(x => x.ExpectedVersion is not null)
                .WithMessage("'ExpectedVersion' must be 1 or greater, or omitted when no summary was saved.");
        }
    }
}
