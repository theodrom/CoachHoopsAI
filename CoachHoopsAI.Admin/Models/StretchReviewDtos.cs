namespace CoachHoopsAI.Admin.Models;

// Saved guided stretch reviews (/api/game-sessions/{id}/stretch-reviews). One shared
// draft per game and checkpoint pair; the API derives the evidence from the stored data.

public sealed class StretchAnswersDto
{
    public List<string> Choices { get; set; } = new();
    public string? SlowBackWhen { get; set; }

    /// <summary>Null: "Other" not ticked. Empty: ticked without details.</summary>
    public string? Other { get; set; }

    public bool NotSure { get; set; }
    public bool Skipped { get; set; }

    public static StretchAnswersDto From(StretchAnswerSnapshot a) => new()
    {
        Choices = a.ChoiceList.ToList(),
        SlowBackWhen = a.SlowBackWhen,
        Other = a.Other,
        NotSure = a.NotSure,
        Skipped = a.Skipped
    };

    public StretchAnswerSnapshot ToSnapshot()
    {
        var choices = StretchQuestions.Choices.Where(c => Choices.Contains(c.Id)).Select(c => c.Id);
        return new StretchAnswerSnapshot(string.Join(",", choices), SlowBackWhen, Other, NotSure, Skipped);
    }
}

public sealed class StretchReviewSaveRequestDto
{
    public Guid OperationId { get; set; }
    public int? ExpectedVersion { get; set; }
    public string ReviewedEvidenceFingerprint { get; set; } = "";
    public StretchAnswersDto Answers { get; set; } = new();
}

/// <summary>What a stretch review is based on, as derived by the API at one moment.</summary>
public sealed class StretchEvidenceDto
{
    public string Fingerprint { get; set; } = "";
    public StretchEvidenceGameDto Game { get; set; } = new();
    public StretchEvidenceCheckpointDto From { get; set; } = new();
    public StretchEvidenceCheckpointDto To { get; set; } = new();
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
    public List<StretchEvidenceObservationDto> Observations { get; set; } = new();

    public GameFormatDto Format => new()
    {
        RegulationPeriods = Game.RegulationPeriods,
        RegulationPeriodMinutes = Game.RegulationPeriodMinutes,
        OvertimePeriodMinutes = Game.OvertimePeriodMinutes
    };
}

public sealed class StretchEvidenceGameDto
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

public sealed class StretchEvidenceCheckpointDto
{
    public Guid Id { get; set; }
    public int Revision { get; set; }
    public string VerificationStatus { get; set; } = "";
    public int CurrentPeriod { get; set; }
    public int ClockRemainingSeconds { get; set; }
    public int HomeScore { get; set; }
    public int AwayScore { get; set; }
}

public sealed class StretchEvidenceObservationDto
{
    public Guid Id { get; set; }
    public string AuthorName { get; set; } = "";
    public bool AuthorVerified { get; set; }
    public string Text { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

/// <summary>A saved draft. No author and no approval status.</summary>
public sealed class StretchReviewDraftDto
{
    public Guid Id { get; set; }
    public Guid GameSessionId { get; set; }
    public Guid FirstCheckpointId { get; set; }
    public Guid SecondCheckpointId { get; set; }
    public int Version { get; set; }
    public StretchAnswersDto Answers { get; set; } = new();
    public StretchEvidenceDto Evidence { get; set; } = new();
    public DateTime CreatedUtc { get; set; }
    public DateTime SavedUtc { get; set; }
}

public sealed class StretchReviewPairDto
{
    public Guid FirstCheckpointId { get; set; }
    public Guid SecondCheckpointId { get; set; }
    public StretchReviewDraftDto? Saved { get; set; }

    /// <summary>Current / Changed / CheckpointMissing; null without a saved draft.</summary>
    public string? SavedEvidenceStatus { get; set; }

    /// <summary>The evidence the data gives now; null when a checkpoint is missing.</summary>
    public StretchEvidenceDto? Current { get; set; }

    public List<Guid> MissingCheckpointIds { get; set; } = new();
}

public sealed class StretchReviewListItemDto
{
    public StretchReviewDraftDto Draft { get; set; } = new();
    public string EvidenceStatus { get; set; } = "";

    public const string Current = "Current";
    public const string Changed = "Changed";
    public const string CheckpointMissing = "CheckpointMissing";
}

public enum StretchSaveOutcomeKind
{
    /// <summary>Saved (a new version, or a retry of an applied save). <see cref="StretchSaveOutcome.Draft"/> is it.</summary>
    Saved,

    /// <summary>Someone else saved first. <see cref="StretchSaveOutcome.Draft"/> is their version.</summary>
    DraftConflict,

    /// <summary>The data changed since the preview. <see cref="StretchSaveOutcome.Current"/> is the evidence now.</summary>
    EvidenceChanged,

    /// <summary>A checkpoint of the pair no longer exists.</summary>
    CheckpointMissing,

    /// <summary>The operation id was used for a different save; nothing was saved.</summary>
    OperationIdReused
}

/// <summary>A save the API answered: saved, or refused with nothing written.</summary>
public sealed record StretchSaveOutcome(
    StretchSaveOutcomeKind Kind,
    string Message,
    StretchReviewDraftDto? Draft = null,
    StretchEvidenceDto? Current = null,
    IReadOnlyList<Guid>? MissingCheckpointIds = null);
