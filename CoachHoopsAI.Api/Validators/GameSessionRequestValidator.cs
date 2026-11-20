using CoachHoopsAI.Api.Contracts;
using FluentValidation;

namespace CoachHoopsAI.Api.Validators
{
    public class GameSessionRequestValidator : AbstractValidator<GameSessionRequest>
    {
        public const int TeamNameMaxLength = 80;
        public const int OfficialNameMaxLength = 80;
        public const int MaxOfficials = 10;

        public GameSessionRequestValidator(IValidator<GameFormatDto> gameFormatValidator)
        {
            RuleFor(x => x.HomeTeamName)
                .NotEmpty().WithMessage("'HomeTeamName' must be provided.")
                .MaximumLength(TeamNameMaxLength);

            RuleFor(x => x.AwayTeamName)
                .NotEmpty().WithMessage("'AwayTeamName' must be provided.")
                .MaximumLength(TeamNameMaxLength);

            // Home and Away names may be identical (e.g. two squads of the same club).
            // The sides are told apart by role, never by name - MyTeam is a side.

            RuleFor(x => x.MyTeam)
                .Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("'MyTeam' must be provided.")
                .Must(v => GameSessionMappings.TryParseTeamSide(v, out _))
                .WithMessage("MyTeam must be either 'Home' or 'Away'.");

            RuleFor(x => x.GameDate)
                .Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("'GameDate' must be provided.")
                .Must(d => d!.Value.Year >= 1900).WithMessage("GameDate must be a valid date.");

            RuleFor(x => x.GameFormat)
                .NotNull().WithMessage("'GameFormat' must be provided.")
                .DependentRules(() =>
                {
                    RuleFor(x => x.GameFormat!).SetValidator(gameFormatValidator);
                });

            RuleFor(x => x.Competition).MaximumLength(120);
            RuleFor(x => x.Season).MaximumLength(20);
            RuleFor(x => x.VenueName).MaximumLength(120);
            RuleFor(x => x.City).MaximumLength(80);

            RuleFor(x => x.NeutralSite)
                .Must(v => GameSessionMappings.TryParseNeutralSite(v, out _))
                .WithMessage("NeutralSite must be one of: Yes, No, Unknown.");

            RuleFor(x => x.Officials)
                .Must(o => o == null || o.Count(n => !string.IsNullOrWhiteSpace(n)) <= MaxOfficials)
                .WithMessage($"At most {MaxOfficials} officials can be listed.");

            RuleForEach(x => x.Officials)
                .MaximumLength(OfficialNameMaxLength);
        }
    }
}
