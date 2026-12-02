using CoachHoopsAI.Api.Contracts;
using FluentValidation;

namespace CoachHoopsAI.Api.Validators
{
    public class CheckpointVerificationRequestValidator : AbstractValidator<CheckpointVerificationRequest>
    {
        public CheckpointVerificationRequestValidator()
        {
            RuleFor(x => x.Revision)
                .Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("'Revision' must be provided: the revision of the checkpoint that was checked.")
                .GreaterThanOrEqualTo(1).WithMessage("'Revision' must be 1 or greater.");
        }
    }

    public class GameObservationRequestValidator : AbstractValidator<GameObservationRequest>
    {
        // Applied to the trimmed values that are stored.
        public const int AuthorNameMaxLength = 80;
        public const int TextMaxLength = 4000;

        public GameObservationRequestValidator()
        {
            RuleFor(x => x.OperationId)
                .Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("'OperationId' must be provided: a client-generated id for this submission, reused when retrying it.")
                .NotEqual(Guid.Empty).WithMessage("'OperationId' must not be an empty GUID.");

            // NotEmpty also rejects whitespace-only text.
            RuleFor(x => x.AuthorName)
                .Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("'AuthorName' must be provided.")
                .Must(v => v!.Trim().Length <= AuthorNameMaxLength)
                .WithMessage($"'AuthorName' must be {AuthorNameMaxLength} characters or fewer.");

            RuleFor(x => x.Text)
                .Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("'Text' must be provided.")
                .Must(v => v!.Trim().Length <= TextMaxLength)
                .WithMessage($"'Text' must be {TextMaxLength} characters or fewer.");
        }
    }
}
