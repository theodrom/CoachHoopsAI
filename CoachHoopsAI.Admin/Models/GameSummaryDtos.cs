namespace CoachHoopsAI.Admin.Models;

// Post-game summary (/api/game-sessions/{id}/summary). The API writes the summary text
// from the recorded checkpoints and computes every status; Admin only displays them.

/// <summary>Mirrors <c>GameSummaryStateResponse</c>.</summary>
public sealed class GameSummaryStateDto
{
    public const string None = "None";
    public const string UpToDate = "UpToDate";
    public const string DataChanged = "DataChanged";

    public GameSessionDto Game { get; init; } = new();
    public int CheckpointCount { get; init; }
    public bool CanCreate { get; init; }
    public string Status { get; init; } = None;
    public GameSummaryDto? Saved { get; init; }
    public List<GameSummaryLineDto> ChangesSinceSaved { get; init; } = new();
    public GameSummaryVerificationDto? Verification { get; init; }
}

public sealed class GameSummaryDto
{
    public Guid Id { get; init; }
    public Guid GameSessionId { get; init; }
    public int Version { get; init; }
    public string Generator { get; init; } = "";
    public string EvidenceFingerprint { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
    public DateTime SavedUtc { get; init; }
    public List<GameSummarySectionDto> Sections { get; init; } = new();
    public GameSummaryChangeNoteDto? ChangeNote { get; init; }
    public List<GameSummaryUsedCheckpointDto> Checkpoints { get; init; } = new();

    public GameSummarySectionDto? Section(string key) => Sections.FirstOrDefault(s => s.Key == key);

    public string? Line(string section, string key) => Section(section)?.Lines.FirstOrDefault(l => l.Key == key)?.Text;
}

public sealed class GameSummarySectionDto
{
    public string Key { get; init; } = "";
    public string Title { get; init; } = "";
    public List<GameSummaryLineDto> Lines { get; init; } = new();
    public GameSummaryTableDto? Table { get; init; }
}

public sealed class GameSummaryLineDto
{
    public string Key { get; init; } = "";
    public string Text { get; init; } = "";
}

public sealed class GameSummaryTableDto
{
    public string HomeHeading { get; init; } = "";
    public string AwayHeading { get; init; } = "";
    public List<GameSummaryTableRowDto> Rows { get; init; } = new();
}

public sealed class GameSummaryTableRowDto
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string Home { get; init; } = "";
    public string Away { get; init; } = "";
}

public sealed class GameSummaryChangeNoteDto
{
    public int FromVersion { get; init; }
    public bool TextChanged { get; init; }
    public List<GameSummaryLineDto> Lines { get; init; } = new();
}

public sealed class GameSummaryUsedCheckpointDto
{
    public Guid Id { get; init; }
    public int Revision { get; init; }
    public string Label { get; init; } = "";
    public string VerificationAtSave { get; init; } = "";
}

/// <summary>The current verification of a checkpoint the summary used, against the revision it used.</summary>
public static class GameSummaryVerificationStates
{
    public const string Verified = "Verified";
    public const string NotVerified = "NotVerified";
    public const string ChangedSinceSummary = "ChangedSinceSummary";
    public const string NoLongerRecorded = "NoLongerRecorded";
}

public sealed class GameSummaryVerificationDto
{
    public int Checkpoints { get; init; }
    public int Verified { get; init; }
    public int NotVerified { get; init; }
    public int ChangedSinceSummary { get; init; }
    public int NoLongerRecorded { get; init; }
    public bool LatestVerified { get; init; }
    public List<GameSummaryCheckpointVerificationDto> Items { get; init; } = new();
}

public sealed class GameSummaryCheckpointVerificationDto
{
    public Guid CheckpointId { get; init; }
    public string Label { get; init; } = "";
    public int Revision { get; init; }
    public int? CurrentRevision { get; init; }
    public string State { get; init; } = "";
    public bool IsLatest { get; init; }
}

public sealed class GameSummarySaveRequestDto
{
    public Guid OperationId { get; set; }
    public int? ExpectedVersion { get; set; }
}
