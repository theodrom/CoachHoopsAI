using CoachHoopsAI.Api.Contracts;
using FluentValidation;

namespace CoachHoopsAI.Api.Validators
{
    // Format-independent checks for a checkpoint entry. Whether the period and clock
    // fit the game is checked against the session's stored GameFormat by
    // GameCheckpointService (CheckpointRules.ValidateTiming), since the request does
    // not carry the format.
    public class GameCheckpointRequestValidator : AbstractValidator<GameCheckpointRequest>
    {
        public GameCheckpointRequestValidator(
            IValidator<GameTimingDto> gameTimingValidator,
            IValidator<CheckpointTeamStatsDto> statsValidator)
        {
            RuleFor(x => x.Timing)
                .NotNull().WithMessage("'Timing' must be provided.")
                .DependentRules(() =>
                {
                    RuleFor(x => x.Timing!).SetValidator(gameTimingValidator);
                });

            RuleFor(x => x.HomeScore)
                .NotNull().WithMessage("'HomeScore' must be provided.")
                .GreaterThanOrEqualTo(0);

            RuleFor(x => x.AwayScore)
                .NotNull().WithMessage("'AwayScore' must be provided.")
                .GreaterThanOrEqualTo(0);

            RuleFor(x => x.HomeStats!).SetValidator(statsValidator).When(x => x.HomeStats != null);
            RuleFor(x => x.AwayStats!).SetValidator(statsValidator).When(x => x.AwayStats != null);

            // The checkpoint score is authoritative: box-score points, when supplied,
            // must agree with it - both a recorded Points count and the points implied
            // by the made shots (2 x FGM + 3PM + FTM, every made three being one of
            // the field goals plus one extra point) once all three makes are known.
            RuleFor(x => x).Custom((request, context) =>
            {
                CheckPointsAgree(request.HomeStats, request.HomeScore, nameof(request.HomeStats), nameof(request.HomeScore), context);
                CheckPointsAgree(request.AwayStats, request.AwayScore, nameof(request.AwayStats), nameof(request.AwayScore), context);
            });
        }

        private static void CheckPointsAgree(
            CheckpointTeamStatsDto? stats,
            int? score,
            string statsName,
            string scoreName,
            ValidationContext<GameCheckpointRequest> context)
        {
            if (stats == null || score == null)
                return;

            if (stats.Points.HasValue && stats.Points.Value != score.Value)
            {
                context.AddFailure(
                    $"{statsName}.{nameof(stats.Points)}",
                    $"{statsName}.Points ({stats.Points.Value}) must equal {scoreName} ({score.Value}); the checkpoint score is authoritative.");
            }

            if (stats.FieldGoalsMade.HasValue && stats.ThreePointsMade.HasValue && stats.FreeThrowsMade.HasValue)
            {
                var implied = (2 * stats.FieldGoalsMade.Value) + stats.ThreePointsMade.Value + stats.FreeThrowsMade.Value;
                if (implied != score.Value)
                {
                    context.AddFailure(
                        statsName,
                        $"The made shots in {statsName} add up to {implied} points (2 x FieldGoalsMade + ThreePointsMade + FreeThrowsMade), " +
                        $"which must equal {scoreName} ({score.Value}).");
                }
            }
        }
    }

    public class CorrectGameCheckpointRequestValidator : AbstractValidator<CorrectGameCheckpointRequest>
    {
        public CorrectGameCheckpointRequestValidator(IValidator<GameCheckpointRequest> entryValidator)
        {
            Include(entryValidator);

            RuleFor(x => x.Revision)
                .Cascade(CascadeMode.Stop)
                .NotNull().WithMessage("'Revision' must be provided: the revision of the checkpoint that was opened for correction.")
                .GreaterThanOrEqualTo(1).WithMessage("'Revision' must be 1 or greater.");
        }
    }

    public class CreateGameCheckpointRequestValidator : AbstractValidator<CreateGameCheckpointRequest>
    {
        public CreateGameCheckpointRequestValidator(IValidator<GameCheckpointRequest> entryValidator)
        {
            Include(entryValidator);

            RuleFor(x => x.Source)
                .Must(v => GameCheckpointMappings.TryParseSource(v, out _))
                .WithMessage("Source must be either 'Manual' or 'PeriodEnd'.");

            // Confirming a period end records the moment the period is over.
            RuleFor(x => x.Timing!.ClockRemainingSeconds)
                .Equal(0)
                .When(x => x.Timing != null
                    && GameCheckpointMappings.TryParseSource(x.Source, out var source)
                    && source == Domain.GameCheckpoints.CheckpointSource.PeriodEnd)
                .OverridePropertyName("Timing.ClockRemainingSeconds")
                .WithMessage("A period-end checkpoint is always at 0:00 (ClockRemainingSeconds = 0).");
        }
    }
}
