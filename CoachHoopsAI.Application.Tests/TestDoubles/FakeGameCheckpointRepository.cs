using CoachHoopsAI.Application.Interfaces;
using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;

namespace CoachHoopsAI.Application.Tests.TestDoubles;

// In-memory stand-in for the EF repository, sharing the session fake's store so the
// format guard and lock behave like the real transaction: a write commits only if
// the session's current format has the validated time structure, sets FormatLocked,
// and fails with MomentOccupied when another checkpoint holds the moment.
public class FakeGameCheckpointRepository(FakeGameSessionRepository sessions) : IGameCheckpointRepository
{
    public List<GameCheckpoint> Store { get; } = new();

    // Runs at the start of each AddAsync/UpdateAsync, after the service validated -
    // lets a test simulate a concurrent format edit or checkpoint save.
    public Action<FakeGameCheckpointRepository>? BeforeWrite { get; set; }

    public FakeGameSessionRepository Sessions => sessions;

    // The format each successful write was validated against.
    public List<GameFormat> CommittedWithFormats { get; } = new();

    public Task<IReadOnlyList<GameCheckpoint>> ListAsync(Guid gameSessionId) =>
        Task.FromResult<IReadOnlyList<GameCheckpoint>>(Store.Where(c => c.GameSessionId == gameSessionId).ToList());

    public Task<GameCheckpoint?> GetAsync(Guid gameSessionId, Guid checkpointId) =>
        Task.FromResult(Store.FirstOrDefault(c => c.GameSessionId == gameSessionId && c.Id == checkpointId));

    public Task<GameCheckpoint?> GetAtAsync(Guid gameSessionId, GameTiming timing) =>
        Task.FromResult(Store.FirstOrDefault(c => c.GameSessionId == gameSessionId && c.Entry.Timing == timing));

    public Task<CheckpointWriteStatus> AddAsync(GameCheckpoint checkpoint, GameFormat validatedFormat)
    {
        BeforeWrite?.Invoke(this);

        var claim = Claim(checkpoint.GameSessionId, validatedFormat);
        if (claim != CheckpointWriteStatus.Written)
            return Task.FromResult(claim);

        if (Store.Any(c => c.GameSessionId == checkpoint.GameSessionId && c.Entry.Timing == checkpoint.Entry.Timing))
            return Task.FromResult(CheckpointWriteStatus.MomentOccupied);

        Store.Add(checkpoint);
        Commit(checkpoint.GameSessionId, validatedFormat);
        return Task.FromResult(CheckpointWriteStatus.Written);
    }

    public Task<CheckpointWriteStatus> UpdateAsync(GameCheckpoint checkpoint, GameFormat validatedFormat)
    {
        BeforeWrite?.Invoke(this);

        var claim = Claim(checkpoint.GameSessionId, validatedFormat);
        if (claim != CheckpointWriteStatus.Written)
            return Task.FromResult(claim);

        var index = Store.FindIndex(c => c.GameSessionId == checkpoint.GameSessionId && c.Id == checkpoint.Id);
        if (index < 0)
            return Task.FromResult(CheckpointWriteStatus.CheckpointNotFound);

        if (Store.Any(c => c.GameSessionId == checkpoint.GameSessionId && c.Id != checkpoint.Id && c.Entry.Timing == checkpoint.Entry.Timing))
            return Task.FromResult(CheckpointWriteStatus.MomentOccupied);

        // Like the EF Revision guard: only a correction of the stored revision commits.
        var stored = Store[index];
        if (stored.Revision != checkpoint.Revision - 1)
            return Task.FromResult(CheckpointWriteStatus.RevisionChanged);

        // The recorded Verification is never written by a correction.
        Store[index] = stored with { Entry = checkpoint.Entry, CorrectedUtc = checkpoint.CorrectedUtc, Revision = checkpoint.Revision };
        Commit(checkpoint.GameSessionId, validatedFormat);
        return Task.FromResult(CheckpointWriteStatus.Written);
    }

    // Runs at the start of VerifyAsync - lets a test commit a correction between the
    // service's read and the verification write.
    public Action<FakeGameCheckpointRepository>? BeforeVerify { get; set; }

    public Task<CheckpointVerifyWriteStatus> VerifyAsync(Guid gameSessionId, Guid checkpointId, CheckpointVerification verification)
    {
        BeforeVerify?.Invoke(this);

        var index = Store.FindIndex(c => c.GameSessionId == gameSessionId && c.Id == checkpointId);
        if (index < 0)
            return Task.FromResult(CheckpointVerifyWriteStatus.CheckpointNotFound);

        if (Store[index].Revision != verification.Revision)
            return Task.FromResult(CheckpointVerifyWriteStatus.RevisionChanged);

        Store[index] = Store[index] with { Verification = verification };
        return Task.FromResult(CheckpointVerifyWriteStatus.Written);
    }

    private CheckpointWriteStatus Claim(Guid gameSessionId, GameFormat validatedFormat)
    {
        if (!sessions.Store.TryGetValue(gameSessionId, out var session))
            return CheckpointWriteStatus.SessionNotFound;

        return session.Details.GameFormat.HasSameTimeStructure(validatedFormat)
            ? CheckpointWriteStatus.Written
            : CheckpointWriteStatus.FormatChanged;
    }

    private void Commit(Guid gameSessionId, GameFormat validatedFormat)
    {
        sessions.LockFormat(gameSessionId);
        CommittedWithFormats.Add(validatedFormat);
    }
}
