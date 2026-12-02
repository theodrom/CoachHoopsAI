using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Domain.StretchReviews;
using FluentValidation;

namespace CoachHoopsAI.Api.Validators
{
    public class StretchReviewSaveRequestValidator : AbstractValidator<StretchReviewSaveRequest>
    {
        public StretchReviewSaveRequestValidator()
        {
            RuleFor(x => x.OperationId)
                .Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("'OperationId' must be provided: a client-generated id for this save, reused only when retrying it.")
                .NotEqual(Guid.Empty).WithMessage("'OperationId' must not be an empty GUID.");

            RuleFor(x => x.ExpectedVersion)
                .GreaterThanOrEqualTo(StretchReviewDraft.FirstVersion)
                .When(x => x.ExpectedVersion is not null)
                .WithMessage("'ExpectedVersion' must be 1 or greater, or omitted when no draft was saved.");

            RuleFor(x => x.ReviewedEvidenceFingerprint)
                .NotEmpty().WithMessage("'ReviewedEvidenceFingerprint' must be provided: the fingerprint of the evidence the preview was built from.");

            RuleFor(x => x.Answers)
                .Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("'Answers' must be provided.")
                .Custom((answers, context) =>
                {
                    foreach (var problem in answers!.ToDomain().Problems())
                        context.AddFailure("Answers", problem);
                });
        }
    }
}
