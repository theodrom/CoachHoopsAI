using CoachHoopsAI.Admin.Models;

namespace CoachHoopsAI.Admin.Services;

/// <summary>
/// The API answered 409 Conflict with ProblemDetails: the request clashes with what is
/// already stored (e.g. a checkpoint already holds that moment, or the game's format is
/// locked by its checkpoints). <see cref="ExistingCheckpoint"/> is set when the API
/// names the checkpoint the coach should edit instead.
/// </summary>
public sealed class ApiConflictException(string title, string? detail, GameCheckpointDto? existingCheckpoint = null)
    : Exception(string.IsNullOrWhiteSpace(detail) ? title : $"{title} {detail}")
{
    public string Title { get; } = title;
    public string? Detail { get; } = detail;
    public GameCheckpointDto? ExistingCheckpoint { get; } = existingCheckpoint;
}
