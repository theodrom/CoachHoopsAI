using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.StretchReviews;

namespace CoachHoopsAI.Api.Contracts
{
    // Guided stretch review: saved drafts, one shared draft per game and checkpoint pair.

    // The coach's answers to "What stood out in this stretch?", by stable id.
    public class StretchAnswersDto
    {
        // Choice ids (see StretchQuestions.ChoiceIds); any order, no duplicates.
        public List<string>? Choices { get; set; }

        // Optional follow-up of "slow-back": when the coach noticed it.
        public string? SlowBackWhen { get; set; }

        // Null: "Other" not ticked. Empty: ticked without details. At most 300 characters.
        public string? Other { get; set; }

        public bool NotSure { get; set; }

        // The question was skipped: no other answer may be given.
        public bool Skipped { get; set; }
    }

    // PUT /api/game-sessions/{sessionId}/stretch-reviews/pair?first=&second=
    public class StretchReviewSaveRequest
    {
        // Required: a client-generated id for this save, repeated unchanged only to
        // retry it (e.g. after a lost response). A retry of a save that was applied
        // returns that version (200) and writes nothing.
        public Guid? OperationId { get; set; }

        // The saved version the coach opened; omit (null) when there was no saved draft.
        // A save based on an older version is refused (409, reason DraftConflict).
        public int? ExpectedVersion { get; set; }

        // Required: the fingerprint of the evidence the coach's preview was built from,
        // as returned by GET .../pair. If the game's data now gives different evidence,
        // nothing is saved (409, reason EvidenceChanged).
        public string? ReviewedEvidenceFingerprint { get; set; }

        public StretchAnswersDto? Answers { get; set; }
    }

    // What a stretch review is based on, derived by the server from the stored game,
    // checkpoints and observations. Saved with each draft; also returned for the data now.
    public class StretchEvidenceResponse
    {
        // Identifies this exact evidence; send it back as reviewedEvidenceFingerprint.
        public string Fingerprint { get; set; } = "";

        public StretchEvidenceGameResponse Game { get; set; } = new();

        // In game order (From is earlier), whichever order the pair was selected in.
        public StretchEvidenceCheckpointResponse From { get; set; } = new();
        public StretchEvidenceCheckpointResponse To { get; set; } = new();

        public int FromElapsedGameSeconds { get; set; }
        public int ToElapsedGameSeconds { get; set; }
        public int ElapsedGameSeconds { get; set; }

        public bool ScoresConsistent { get; set; }
        public List<string> DecreasedScoreSides { get; set; } = new();
        public int? HomePoints { get; set; }
        public int? AwayPoints { get; set; }
        public int? MyTeamPoints { get; set; }
        public int? OpponentPoints { get; set; }
        public int FromMyTeamMargin { get; set; }
        public int ToMyTeamMargin { get; set; }
        public int? MyTeamMarginChange { get; set; }

        // The game's staff observations, oldest first. Recorded for the game and NOT
        // linked to this stretch; author names are self-declared.
        public List<StretchEvidenceObservationResponse> Observations { get; set; } = new();
    }

    public class StretchEvidenceGameResponse
    {
        public string HomeTeamName { get; set; } = "";
        public string AwayTeamName { get; set; } = "";
        public string MyTeam { get; set; } = "";
        public string MyTeamName { get; set; } = "";
        public string OpponentTeamName { get; set; } = "";
        public int RegulationPeriods { get; set; }
        public int RegulationPeriodMinutes { get; set; }
        public int OvertimePeriodMinutes { get; set; }
    }

    public class StretchEvidenceCheckpointResponse
    {
        public Guid Id { get; set; }
        public int Revision { get; set; }

        // NotVerified / Verified / ChangedSinceVerified, at the time of the evidence.
        public string VerificationStatus { get; set; } = "";

        public int CurrentPeriod { get; set; }
        public int ClockRemainingSeconds { get; set; }
        public int HomeScore { get; set; }
        public int AwayScore { get; set; }
    }

    public class StretchEvidenceObservationResponse
    {
        public Guid Id { get; set; }
        public string AuthorName { get; set; } = "";

        // Always false: there is no staff sign-in yet.
        public bool AuthorVerified { get; set; }

        public string Text { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
    }

    // A saved draft. No author and no approval status: drafts are an unverified local
    // handoff, replaced by any explicit save.
    public class StretchReviewDraftResponse
    {
        public Guid Id { get; set; }
        public Guid GameSessionId { get; set; }

        // The pair in storage order (not game order); Evidence has game order.
        public Guid FirstCheckpointId { get; set; }
        public Guid SecondCheckpointId { get; set; }

        public int Version { get; set; }
        public StretchAnswersDto Answers { get; set; } = new();
        public StretchEvidenceResponse Evidence { get; set; } = new();
        public DateTime CreatedUtc { get; set; }
        public DateTime SavedUtc { get; set; }
    }

    // GET .../stretch-reviews/pair?first=&second= (either order).
    public class StretchReviewPairResponse
    {
        public Guid FirstCheckpointId { get; set; }
        public Guid SecondCheckpointId { get; set; }

        // The pair's saved draft, or null when none is saved yet.
        public StretchReviewDraftResponse? Saved { get; set; }

        // How the saved evidence relates to the data now: Current, Changed, or
        // CheckpointMissing; null without a saved draft.
        public string? SavedEvidenceStatus { get; set; }

        // The evidence the game's data gives now; null when a checkpoint is missing.
        public StretchEvidenceResponse? Current { get; set; }

        public List<Guid> MissingCheckpointIds { get; set; } = new();
    }

    // GET .../stretch-reviews: the game's saved drafts, most recently saved first.
    public class StretchReviewListItemResponse
    {
        public StretchReviewDraftResponse Draft { get; set; } = new();

        // Current, Changed, or CheckpointMissing.
        public string EvidenceStatus { get; set; } = "";
    }

    public static class StretchReviewMappings
    {
        public static StretchAnswers ToDomain(this StretchAnswersDto dto)
        {
            ArgumentNullException.ThrowIfNull(dto);
            return new StretchAnswers
            {
                Choices = dto.Choices?.ToList() ?? [],
                SlowBackWhen = dto.SlowBackWhen,
                Other = dto.Other,
                NotSure = dto.NotSure,
                Skipped = dto.Skipped
            };
        }

        public static StretchAnswersDto ToDto(this StretchAnswers answers) => new()
        {
            Choices = answers.Choices.ToList(),
            SlowBackWhen = answers.SlowBackWhen,
            Other = answers.Other,
            NotSure = answers.NotSure,
            Skipped = answers.Skipped
        };

        public static StretchEvidenceResponse ToResponse(this StretchEvidence evidence, string fingerprint)
        {
            ArgumentNullException.ThrowIfNull(evidence);
            var myTeamIsHome = evidence.Game.MyTeam == Domain.GameSessions.TeamSide.Home;
            return new StretchEvidenceResponse
            {
                Fingerprint = fingerprint,
                Game = new StretchEvidenceGameResponse
                {
                    HomeTeamName = evidence.Game.HomeTeamName,
                    AwayTeamName = evidence.Game.AwayTeamName,
                    MyTeam = evidence.Game.MyTeam.ToString(),
                    MyTeamName = myTeamIsHome ? evidence.Game.HomeTeamName : evidence.Game.AwayTeamName,
                    OpponentTeamName = myTeamIsHome ? evidence.Game.AwayTeamName : evidence.Game.HomeTeamName,
                    RegulationPeriods = evidence.Game.RegulationPeriods,
                    RegulationPeriodMinutes = evidence.Game.RegulationPeriodMinutes,
                    OvertimePeriodMinutes = evidence.Game.OvertimePeriodMinutes
                },
                From = evidence.From.ToResponse(),
                To = evidence.To.ToResponse(),
                FromElapsedGameSeconds = evidence.FromElapsedGameSeconds,
                ToElapsedGameSeconds = evidence.ToElapsedGameSeconds,
                ElapsedGameSeconds = evidence.ElapsedGameSeconds,
                ScoresConsistent = evidence.ScoresConsistent,
                DecreasedScoreSides = evidence.DecreasedScoreSides.Select(s => s.ToString()).ToList(),
                HomePoints = evidence.HomePoints,
                AwayPoints = evidence.AwayPoints,
                MyTeamPoints = myTeamIsHome ? evidence.HomePoints : evidence.AwayPoints,
                OpponentPoints = myTeamIsHome ? evidence.AwayPoints : evidence.HomePoints,
                FromMyTeamMargin = evidence.FromMyTeamMargin,
                ToMyTeamMargin = evidence.ToMyTeamMargin,
                MyTeamMarginChange = evidence.MyTeamMarginChange,
                Observations = evidence.Observations.Select(o => new StretchEvidenceObservationResponse
                {
                    Id = o.Id,
                    AuthorName = o.AuthorName,
                    AuthorVerified = false,
                    Text = o.Text,
                    CreatedUtc = o.CreatedUtc
                }).ToList()
            };
        }

        private static StretchEvidenceCheckpointResponse ToResponse(this StretchEvidenceCheckpoint c) => new()
        {
            Id = c.Id,
            Revision = c.Revision,
            VerificationStatus = c.VerificationStatus.ToString(),
            CurrentPeriod = c.CurrentPeriod,
            ClockRemainingSeconds = c.ClockRemainingSeconds,
            HomeScore = c.HomeScore,
            AwayScore = c.AwayScore
        };

        public static StretchReviewDraftResponse ToResponse(this StretchReviewDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);
            return new StretchReviewDraftResponse
            {
                Id = draft.Id,
                GameSessionId = draft.GameSessionId,
                FirstCheckpointId = draft.Pair.FirstCheckpointId,
                SecondCheckpointId = draft.Pair.SecondCheckpointId,
                Version = draft.Version,
                Answers = draft.Answers.ToDto(),
                Evidence = draft.Evidence.ToResponse(draft.EvidenceFingerprint),
                CreatedUtc = draft.CreatedUtc,
                SavedUtc = draft.SavedUtc
            };
        }

        public static StretchEvidenceResponse? ToResponse(this StretchCurrentEvidence current) =>
            current.Evidence is { } evidence ? evidence.ToResponse(current.Fingerprint!) : null;

        public static StretchReviewPairResponse ToResponse(this StretchReviewPairResult result, Guid first, Guid second)
        {
            ArgumentNullException.ThrowIfNull(result);
            var pair = StretchPair.Of(first, second);
            return new StretchReviewPairResponse
            {
                FirstCheckpointId = pair.FirstCheckpointId,
                SecondCheckpointId = pair.SecondCheckpointId,
                Saved = result.Saved?.ToResponse(),
                SavedEvidenceStatus = result.Saved is { } saved && result.Current is { } current
                    ? current.StatusOf(saved).ToString()
                    : null,
                Current = result.Current?.ToResponse(),
                MissingCheckpointIds = result.Current?.MissingCheckpointIds.ToList() ?? new()
            };
        }

        public static StretchReviewListItemResponse ToResponse(this StretchReviewListItem item) => new()
        {
            Draft = item.Draft.ToResponse(),
            EvidenceStatus = item.Status.ToString()
        };
    }
}
