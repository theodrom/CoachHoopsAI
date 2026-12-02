using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameObservations;
using CoachHoopsAI.Domain.GameReview;
using CoachHoopsAI.Domain.GameSessions;

namespace CoachHoopsAI.Domain.StretchReviews
{
    // What a stretch review is based on, captured at one moment: the game details
    // that label it, both checkpoints exactly as recorded (id, revision, verification
    // status, moment, score), the comparison values shown for the stretch, and the
    // game's staff observations. It is derived on the server from the stored review
    // data (GameReviewCalculator.Compare plus the observation list) and saved with a
    // draft, so a reopened draft shows the evidence it was written against even after
    // the record changed.
    //
    // Staff observations are recorded for the game and are not linked to any stretch.
    // They are included as context only - never as a description of this stretch.
    //
    // Interval box-score counts are deliberately not part of the evidence: the stretch
    // review and its draft do not show them. A box-score correction still changes the
    // evidence, because it raises the checkpoint's revision.
    public sealed record StretchEvidence
    {
        public required StretchEvidenceGame Game { get; init; }
        public required StretchEvidenceCheckpoint From { get; init; }
        public required StretchEvidenceCheckpoint To { get; init; }

        public required int FromElapsedGameSeconds { get; init; }
        public required int ToElapsedGameSeconds { get; init; }
        public required int ElapsedGameSeconds { get; init; }

        public required bool ScoresConsistent { get; init; }
        public required IReadOnlyList<TeamSide> DecreasedScoreSides { get; init; }
        public required int? HomePoints { get; init; }
        public required int? AwayPoints { get; init; }
        public required int FromMyTeamMargin { get; init; }
        public required int ToMyTeamMargin { get; init; }
        public required int? MyTeamMarginChange { get; init; }

        // Oldest first, as the game lists them.
        public required IReadOnlyList<StretchEvidenceObservation> Observations { get; init; }

        public static StretchEvidence Create(
            GameSessionDetails details, CheckpointComparison comparison, IEnumerable<GameObservation> observations)
        {
            ArgumentNullException.ThrowIfNull(details);
            ArgumentNullException.ThrowIfNull(comparison);
            ArgumentNullException.ThrowIfNull(observations);

            return new StretchEvidence
            {
                Game = new StretchEvidenceGame
                {
                    HomeTeamName = details.HomeTeamName,
                    AwayTeamName = details.AwayTeamName,
                    MyTeam = details.MyTeam,
                    RegulationPeriods = details.GameFormat.RegulationPeriods,
                    RegulationPeriodMinutes = details.GameFormat.RegulationPeriodMinutes,
                    OvertimePeriodMinutes = details.GameFormat.OvertimePeriodMinutes
                },
                From = StretchEvidenceCheckpoint.Of(comparison.From),
                To = StretchEvidenceCheckpoint.Of(comparison.To),
                FromElapsedGameSeconds = Seconds(comparison.FromElapsedGameTime),
                ToElapsedGameSeconds = Seconds(comparison.ToElapsedGameTime),
                ElapsedGameSeconds = Seconds(comparison.ElapsedGameTime),
                ScoresConsistent = comparison.ScoresConsistent,
                DecreasedScoreSides = comparison.DecreasedScoreSides.ToList(),
                HomePoints = comparison.HomePoints,
                AwayPoints = comparison.AwayPoints,
                FromMyTeamMargin = comparison.FromMyTeamMargin,
                ToMyTeamMargin = comparison.ToMyTeamMargin,
                MyTeamMarginChange = comparison.MyTeamMarginChange,
                Observations = observations
                    .OrderBy(o => o.CreatedUtc)
                    .ThenBy(o => o.Id)
                    .Select(o => new StretchEvidenceObservation
                    {
                        Id = o.Id,
                        AuthorName = o.AuthorName,
                        Text = o.Text,
                        CreatedUtc = o.CreatedUtc
                    })
                    .ToList()
            };
        }

        // The evidence the stored data gives for one pair: the comparison of its two
        // checkpoints (GameReviewCalculator.Compare, in game order whichever order they
        // are given in) plus the game's observations. The service and the save's write
        // transaction both derive it here, so "the same evidence" means the same thing
        // when a save is checked and when it is written.
        public static StretchEvidence ForPair(
            GameSessionDetails details, GameCheckpoint first, GameCheckpoint second, IEnumerable<GameObservation> observations)
        {
            ArgumentNullException.ThrowIfNull(details);
            return Create(details, GameReviewCalculator.Compare(details, first, second), observations);
        }

        // A deterministic digest of everything above. Two evidence snapshots have the
        // same fingerprint exactly when they hold the same values, so a client can
        // prove which evidence it reviewed without sending it back. Built from an
        // explicit canonical text (not a serializer's output), so it is stable across
        // serializer settings and runs.
        public string Fingerprint()
        {
            var text = new StringBuilder();
            void Add(object? value)
            {
                var s = value switch
                {
                    null => "~",
                    IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString() ?? "~"
                };
                text.Append(s.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(s).Append('|');
            }

            Add(Game.HomeTeamName); Add(Game.AwayTeamName); Add(Game.MyTeam);
            Add(Game.RegulationPeriods); Add(Game.RegulationPeriodMinutes); Add(Game.OvertimePeriodMinutes);
            foreach (var c in new[] { From, To })
            {
                Add(c.Id); Add(c.Revision); Add(c.VerificationStatus);
                Add(c.CurrentPeriod); Add(c.ClockRemainingSeconds); Add(c.HomeScore); Add(c.AwayScore);
            }
            Add(FromElapsedGameSeconds); Add(ToElapsedGameSeconds); Add(ElapsedGameSeconds);
            Add(ScoresConsistent); Add(string.Join(",", DecreasedScoreSides));
            Add(HomePoints); Add(AwayPoints); Add(FromMyTeamMargin); Add(ToMyTeamMargin); Add(MyTeamMarginChange);
            Add(Observations.Count);
            foreach (var o in Observations)
            {
                Add(o.Id); Add(o.AuthorName); Add(o.Text); Add(o.CreatedUtc.Ticks);
            }

            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }

        private static int Seconds(TimeSpan time) => (int)time.TotalSeconds;
    }

    public sealed record StretchEvidenceGame
    {
        public required string HomeTeamName { get; init; }
        public required string AwayTeamName { get; init; }
        public required TeamSide MyTeam { get; init; }
        public required int RegulationPeriods { get; init; }
        public required int RegulationPeriodMinutes { get; init; }
        public required int OvertimePeriodMinutes { get; init; }
    }

    // One endpoint of the stretch as it was recorded when the evidence was taken.
    public sealed record StretchEvidenceCheckpoint
    {
        public required Guid Id { get; init; }
        public required int Revision { get; init; }
        public required CheckpointVerificationStatus VerificationStatus { get; init; }
        public required int CurrentPeriod { get; init; }
        public required int ClockRemainingSeconds { get; init; }
        public required int HomeScore { get; init; }
        public required int AwayScore { get; init; }

        public static StretchEvidenceCheckpoint Of(GameCheckpoint checkpoint) => new()
        {
            Id = checkpoint.Id,
            Revision = checkpoint.Revision,
            VerificationStatus = checkpoint.VerificationStatus,
            CurrentPeriod = checkpoint.Entry.Timing.CurrentPeriod,
            ClockRemainingSeconds = (int)checkpoint.Entry.Timing.ClockRemaining.TotalSeconds,
            HomeScore = checkpoint.Entry.HomeScore,
            AwayScore = checkpoint.Entry.AwayScore
        };
    }

    // A staff observation as it read when the evidence was taken. The author name is
    // self-declared (never a verified identity), and the observation is not linked to
    // the stretch.
    public sealed record StretchEvidenceObservation
    {
        public required Guid Id { get; init; }
        public required string AuthorName { get; init; }
        public required string Text { get; init; }
        public required DateTime CreatedUtc { get; init; }
    }
}
