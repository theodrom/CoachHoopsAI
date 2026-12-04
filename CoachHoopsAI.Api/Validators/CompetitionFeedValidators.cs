using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Domain.CompetitionFeeds;
using FluentValidation;

namespace CoachHoopsAI.Api.Validators
{
    // Shape only. Whether the provider is configured is checked by the service against the
    // server's configuration (reported as a ProviderId validation error).
    public class CompetitionFeedMappingRequestValidator : AbstractValidator<CompetitionFeedMappingRequest>
    {
        public CompetitionFeedMappingRequestValidator()
        {
            RuleFor(x => x.CompetitionName)
                .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("'CompetitionName' is required.")
                .Must(v => v is null || v.Trim().Length <= CompetitionFeedRules.CompetitionNameMaxLength)
                .WithMessage($"'CompetitionName' must be at most {CompetitionFeedRules.CompetitionNameMaxLength} characters.");

            RuleFor(x => x.Country)
                .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("'Country' is required.")
                .Must(v => v is null || v.Trim().Length <= CompetitionFeedRules.CountryMaxLength)
                .WithMessage($"'Country' must be at most {CompetitionFeedRules.CountryMaxLength} characters.");

            RuleFor(x => x.Season)
                .Must(v => v is null || v.Trim().Length <= CompetitionFeedRules.SeasonMaxLength)
                .WithMessage($"'Season' must be at most {CompetitionFeedRules.SeasonMaxLength} characters, or omitted.");

            RuleFor(x => x.ProviderId)
                .Must(v => CompetitionFeedRules.IsValidProviderId(v?.Trim()))
                .WithMessage("'ProviderId' must be the id of a provider configured on the server.");

            RuleFor(x => x.ExternalCompetitionId)
                .Must(v => CompetitionFeedRules.IsValidExternalCompetitionId(v?.Trim()))
                .WithMessage($"'ExternalCompetitionId' is required: the provider's competition id, at most " +
                             $"{CompetitionFeedRules.ExternalCompetitionIdMaxLength} characters of letters, digits and . _ : - " +
                             "(not a URL).");

            RuleFor(x => x.ExpectedVersion)
                .GreaterThanOrEqualTo(CompetitionFeedMapping.FirstVersion)
                .When(x => x.ExpectedVersion is not null)
                .WithMessage("'ExpectedVersion' must be 1 or greater.");
        }
    }

    public class CompetitionFeedEnabledRequestValidator : AbstractValidator<CompetitionFeedEnabledRequest>
    {
        public CompetitionFeedEnabledRequestValidator()
        {
            RuleFor(x => x.Enabled).NotNull().WithMessage("'Enabled' must be true or false.");
            RuleFor(x => x.ExpectedVersion)
                .Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("'ExpectedVersion' must be provided: the version the owner opened.")
                .GreaterThanOrEqualTo(CompetitionFeedMapping.FirstVersion).WithMessage("'ExpectedVersion' must be 1 or greater.");
        }
    }
}
