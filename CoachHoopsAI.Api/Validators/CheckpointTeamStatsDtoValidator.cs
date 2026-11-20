using CoachHoopsAI.Api.Contracts;
using FluentValidation;

namespace CoachHoopsAI.Api.Validators
{
    // The TeamStatsDtoValidator rules, applied to counts that may be unknown: every
    // known count must be non-negative, and each made/attempted (or subset) pair is
    // checked only when both of its counts are known. For a side with every count
    // known it accepts and rejects exactly what TeamStatsDtoValidator does, with the
    // same messages (see CheckpointTeamStatsDtoValidatorTests).
    public class CheckpointTeamStatsDtoValidator : AbstractValidator<CheckpointTeamStatsDto>
    {
        public CheckpointTeamStatsDtoValidator()
        {
            RuleFor(x => x.Points).GreaterThanOrEqualTo(0);

            RuleFor(x => x.FieldGoalsMade).GreaterThanOrEqualTo(0);
            RuleFor(x => x.FieldGoalsAttempted).GreaterThanOrEqualTo(0);
            RuleFor(x => x.ThreePointsMade).GreaterThanOrEqualTo(0);
            RuleFor(x => x.ThreePointsAttempted).GreaterThanOrEqualTo(0);
            RuleFor(x => x.FreeThrowsMade).GreaterThanOrEqualTo(0);
            RuleFor(x => x.FreeThrowsAttempted).GreaterThanOrEqualTo(0);
            RuleFor(x => x.OffensiveRebounds).GreaterThanOrEqualTo(0);
            RuleFor(x => x.DefensiveRebounds).GreaterThanOrEqualTo(0);
            RuleFor(x => x.Assists).GreaterThanOrEqualTo(0);
            RuleFor(x => x.Turnovers).GreaterThanOrEqualTo(0);
            RuleFor(x => x.Steals).GreaterThanOrEqualTo(0);
            RuleFor(x => x.Blocks).GreaterThanOrEqualTo(0);
            RuleFor(x => x.PersonalFouls).GreaterThanOrEqualTo(0);

            RuleFor(x => x.FieldGoalsMade)
                .LessThanOrEqualTo(x => x.FieldGoalsAttempted)
                .When(x => x.FieldGoalsMade.HasValue && x.FieldGoalsAttempted.HasValue)
                .WithMessage("FieldGoalsMade cannot exceed FieldGoalsAttempted.");

            RuleFor(x => x.ThreePointsMade)
                .LessThanOrEqualTo(x => x.ThreePointsAttempted)
                .When(x => x.ThreePointsMade.HasValue && x.ThreePointsAttempted.HasValue)
                .WithMessage("ThreePointsMade cannot exceed ThreePointsAttempted.");

            RuleFor(x => x.FreeThrowsMade)
                .LessThanOrEqualTo(x => x.FreeThrowsAttempted)
                .When(x => x.FreeThrowsMade.HasValue && x.FreeThrowsAttempted.HasValue)
                .WithMessage("FreeThrowsMade cannot exceed FreeThrowsAttempted.");

            // Three-pointers are a subset of field goals.
            RuleFor(x => x.ThreePointsMade)
                .LessThanOrEqualTo(x => x.FieldGoalsMade)
                .When(x => x.ThreePointsMade.HasValue && x.FieldGoalsMade.HasValue)
                .WithMessage("ThreePointsMade cannot exceed FieldGoalsMade.");

            RuleFor(x => x.ThreePointsAttempted)
                .LessThanOrEqualTo(x => x.FieldGoalsAttempted)
                .When(x => x.ThreePointsAttempted.HasValue && x.FieldGoalsAttempted.HasValue)
                .WithMessage("ThreePointsAttempted cannot exceed FieldGoalsAttempted.");
        }
    }
}
