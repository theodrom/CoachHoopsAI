using CoachHoopsAI.Admin.Services;

namespace CoachHoopsAI.Admin.Models;

/// <summary>Creates or refreshes a game's summary, and words the outcome for the coach. A save whose outcome is
/// unknown (no usable response) is retried with the same operation id, so the API returns the applied save
/// instead of writing it twice. Every number and status comes from the API.</summary>
public sealed class GameSummarySaveFlow
{
    private (Guid OperationId, int? ExpectedVersion)? _pending;

    public sealed record Result(bool Saved, string Message, bool IsError);

    public async Task<Result> SaveAsync(IGameSummaryApiClient api, Guid gameSessionId, int? expectedVersion)
    {
        var operationId = _pending is { } p && p.ExpectedVersion == expectedVersion ? p.OperationId : Guid.NewGuid();
        _pending = (operationId, expectedVersion);

        GameSummarySaveOutcome outcome;
        try
        {
            outcome = await api.SaveAsync(gameSessionId, new GameSummarySaveRequestDto { OperationId = operationId, ExpectedVersion = expectedVersion });
        }
        catch (ApiClientException)
        {
            return new Result(false, "No answer from the server, so it is not known whether the summary was saved. " +
                                     "Try again - a repeated save is never stored twice.", true);
        }

        _pending = null;
        var version = outcome.Summary?.Version;
        return outcome.Kind switch
        {
            GameSummarySaveOutcomeKind.Saved => outcome.Outcome switch
            {
                "Created" => new Result(true, "Summary created from the recorded checkpoints.", false),
                "Updated" => new Result(true, $"Summary refreshed to version {version} from the current data.", false),
                "Unchanged" => new Result(true, "The summary already matches the recorded data - nothing was saved.", false),
                _ => new Result(true, $"Summary saved (version {version}).", false)
            },
            GameSummarySaveOutcomeKind.SummaryConflict => new Result(false,
                $"Someone refreshed this summary first (now version {version}). Nothing was saved; their version is shown.", true),
            GameSummarySaveOutcomeKind.NoCheckpoints => new Result(false, "Record a checkpoint first - a summary needs at least one.", true),
            GameSummarySaveOutcomeKind.EvidenceKeptChanging => new Result(false,
                "The recorded data kept changing while the summary was being saved. Nothing was saved - try again.", true),
            _ => new Result(false, "The game no longer exists.", true)
        };
    }
}

/// <summary>Coach-facing wording of the statuses the API returns.</summary>
public static class GameSummaryText
{
    public static string SavedAt(GameSummaryDto s) =>
        $"version {s.Version} · saved {s.SavedUtc.ToUniversalTime():d MMM yyyy, HH:mm} UTC";

    public static string VerificationState(GameSummaryCheckpointVerificationDto item) => item.State switch
    {
        GameSummaryVerificationStates.Verified => "verified",
        GameSummaryVerificationStates.NotVerified => "not verified",
        GameSummaryVerificationStates.ChangedSinceSummary => $"corrected since this summary (now revision {item.CurrentRevision})",
        _ => "no longer recorded"
    };

    public static string VerificationAtSave(string status) => status switch
    {
        "Verified" => "verified",
        "ChangedSinceVerified" => "corrected since verified",
        _ => "not verified"
    };

    // "Data check now: 2 of 5 checkpoints in this summary verified · latest score not verified".
    public static string DataCheck(GameSummaryVerificationDto v)
    {
        var parts = new List<string> { $"{v.Verified} of {v.Checkpoints} checkpoint{(v.Checkpoints == 1 ? "" : "s")} in this summary verified" };
        if (v.ChangedSinceSummary > 0)
            parts.Add($"{v.ChangedSinceSummary} corrected since this summary");
        if (v.NoLongerRecorded > 0)
            parts.Add($"{v.NoLongerRecorded} no longer recorded");
        parts.Add(v.LatestVerified ? "latest score verified" : "latest score not verified");
        return string.Join(" · ", parts);
    }
}
