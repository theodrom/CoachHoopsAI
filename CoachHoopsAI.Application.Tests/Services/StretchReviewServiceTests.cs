using CoachHoopsAI.Application.Models;
using CoachHoopsAI.Application.Services;
using CoachHoopsAI.Application.Tests.TestDoubles;
using CoachHoopsAI.Domain.GameCheckpoints;
using CoachHoopsAI.Domain.GameContext;
using CoachHoopsAI.Domain.GameObservations;
using CoachHoopsAI.Domain.GameSessions;
using CoachHoopsAI.Domain.StretchReviews;

namespace CoachHoopsAI.Application.Tests.Services;

public class StretchReviewServiceTests
{
    private readonly FakeGameSessionRepository _sessions = new();
    private readonly FakeGameCheckpointRepository _checkpoints;
    private readonly FakeGameObservationRepository _observations = new();
    private readonly FakeStretchReviewRepository _drafts = new();
    private readonly StretchReviewService _sut;

    private readonly Guid _game;
    private readonly GameCheckpoint _q1;
    private readonly GameCheckpoint _q3;

    public StretchReviewServiceTests()
    {
        _checkpoints = new FakeGameCheckpointRepository(_sessions);
        _sut = new StretchReviewService(_sessions, _checkpoints, _observations, _drafts);
        _drafts.EvidenceGuard = GuardFromStoredData;

        _game = NewGame();
        _q1 = AddCheckpoint(1, 18, 20);
        AddCheckpoint(2, 36, 39);
        _q3 = AddCheckpoint(3, 55, 56);
    }

    private Guid NewGame()
    {
        var session = new GameSession
        {
            Id = Guid.NewGuid(),
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
            Details = new GameSessionDetails
            {
                HomeTeamName = "Falcons",
                AwayTeamName = "Hawks",
                MyTeam = TeamSide.Away,
                GameDate = new DateOnly(2026, 11, 28),
                GameFormat = new GameFormat { RegulationPeriods = 4, RegulationPeriodMinutes = 10, OvertimePeriodMinutes = 5 }
            }
        };
        _sessions.Store.Add(session.Id, session);
        return session.Id;
    }

    private GameCheckpoint AddCheckpoint(int period, int home, int away)
    {
        var checkpoint = new GameCheckpoint
        {
            Id = Guid.NewGuid(),
            GameSessionId = _game,
            Source = CheckpointSource.PeriodEnd,
            CreatedUtc = DateTime.UtcNow,
            Entry = new CheckpointEntry
            {
                Timing = new GameTiming { CurrentPeriod = period, ClockRemaining = TimeSpan.Zero },
                HomeScore = home,
                AwayScore = away
            }
        };
        _checkpoints.Store.Add(checkpoint);
        return checkpoint;
    }

    // What the real write re-checks while it holds the evidence rows: the evidence the
    // stored data gives now, by the same Domain function the service uses.
    private StretchReviewWriteStatus GuardFromStoredData(StretchReviewDraft draft)
    {
        if (!_sessions.Store.TryGetValue(draft.GameSessionId, out var session))
            return StretchReviewWriteStatus.GameNotFound;
        var first = _checkpoints.Store.SingleOrDefault(c => c.GameSessionId == draft.GameSessionId && c.Id == draft.Pair.FirstCheckpointId);
        var second = _checkpoints.Store.SingleOrDefault(c => c.GameSessionId == draft.GameSessionId && c.Id == draft.Pair.SecondCheckpointId);
        if (first == null || second == null)
            return StretchReviewWriteStatus.CheckpointMissing;
        var notes = _observations.Store.Where(o => o.GameSessionId == draft.GameSessionId).ToList();
        return StretchEvidence.ForPair(session.Details, first, second, notes).Fingerprint() == draft.EvidenceFingerprint
            ? StretchReviewWriteStatus.Written
            : StretchReviewWriteStatus.EvidenceChanged;
    }

    private void Replace(GameCheckpoint updated) =>
        _checkpoints.Store[_checkpoints.Store.FindIndex(c => c.Id == updated.Id)] = updated;

    private void AddObservation(string author, string text) => _observations.Store.Add(new GameObservation
    {
        Id = Guid.NewGuid(),
        GameSessionId = _game,
        OperationId = Guid.NewGuid(),
        AuthorName = author,
        Text = text,
        CreatedUtc = DateTime.UtcNow
    });

    private static readonly StretchAnswers Turnovers = new() { Choices = ["turnovers"] };
    private static readonly StretchAnswers SlowBack = new() { Choices = ["slow-back"], SlowBackWhen = "after-shots", Other = "  their press " };

    private async Task<string> CurrentFingerprint(Guid? first = null, Guid? second = null)
    {
        var pair = await _sut.GetPairAsync(_game, first ?? _q1.Id, second ?? _q3.Id);
        return pair.Current!.Fingerprint!;
    }

    private async Task<StretchReviewSaveResult> Save(StretchAnswers answers, int? expectedVersion, Guid? operationId = null,
        string? fingerprint = null, bool reverse = false)
    {
        var (first, second) = reverse ? (_q3.Id, _q1.Id) : (_q1.Id, _q3.Id);
        fingerprint ??= await CurrentFingerprint(first, second);
        return await _sut.SaveAsync(_game, first, second,
            new StretchReviewSave(operationId ?? Guid.NewGuid(), expectedVersion, fingerprint, answers));
    }

    // ---- Reading a pair ----

    [Fact]
    public async Task GetPair_WithoutSavedDraft_ReturnsTheCurrentEvidence_InEitherOrder()
    {
        var forward = await _sut.GetPairAsync(_game, _q1.Id, _q3.Id);
        var reverse = await _sut.GetPairAsync(_game, _q3.Id, _q1.Id);

        Assert.Equal(StretchReviewPairStatus.Found, forward.Status);
        Assert.Null(forward.Saved);
        Assert.True(forward.Current!.Available);
        Assert.Equal(_q1.Id, forward.Current.Evidence!.From.Id);
        Assert.Equal(_q3.Id, forward.Current.Evidence.To.Id);
        Assert.Equal(37, forward.Current.Evidence.HomePoints);
        Assert.Equal(forward.Current.Fingerprint, reverse.Current!.Fingerprint);
    }

    [Fact]
    public async Task GetPair_Rejects_SameCheckpoint_UnknownGame_AndAMissingCheckpointWithoutDraft()
    {
        Assert.Equal(StretchReviewPairStatus.SameCheckpoint, (await _sut.GetPairAsync(_game, _q1.Id, _q1.Id)).Status);
        Assert.Equal(StretchReviewPairStatus.SessionNotFound, (await _sut.GetPairAsync(Guid.NewGuid(), _q1.Id, _q3.Id)).Status);
        Assert.Equal(StretchReviewPairStatus.CheckpointNotFound, (await _sut.GetPairAsync(_game, _q1.Id, Guid.NewGuid())).Status);
    }

    // ---- Saving ----

    [Fact]
    public async Task FirstSave_CreatesVersion1_WithServerDerivedEvidence_AndNormalizedAnswers()
    {
        var op = Guid.NewGuid();
        AddObservation("Maria (head coach)", "Their press rattled our guards.");

        var result = await Save(SlowBack, expectedVersion: null, operationId: op);

        Assert.Equal(StretchReviewSaveStatus.Created, result.Status);
        var draft = result.Draft!;
        Assert.Equal(1, draft.Version);
        Assert.Equal(StretchPair.Of(_q1.Id, _q3.Id), draft.Pair);
        Assert.Equal(op, draft.LastOperationId);
        Assert.Equal("their press", draft.Answers.Other);
        Assert.Equal(await CurrentFingerprint(), draft.EvidenceFingerprint);
        Assert.Equal(draft.Evidence.Fingerprint(), draft.EvidenceFingerprint);
        Assert.Equal("Maria (head coach)", Assert.Single(draft.Evidence.Observations).AuthorName);
        Assert.Equal(55, draft.Evidence.To.HomeScore);
        Assert.Single(_drafts.Store);
    }

    [Fact]
    public async Task ReverseOrder_OpensAndUpdatesTheSameDraft()
    {
        var created = await Save(Turnovers, null);

        var reopened = await _sut.GetPairAsync(_game, _q3.Id, _q1.Id);
        Assert.Equal(created.Draft!.Id, reopened.Saved!.Id);

        var updated = await Save(SlowBack, expectedVersion: 1, reverse: true);

        Assert.Equal(StretchReviewSaveStatus.Updated, updated.Status);
        Assert.Equal(2, updated.Draft!.Version);
        Assert.Equal(created.Draft.Id, updated.Draft.Id);
        Assert.Equal(created.Draft.CreatedUtc, updated.Draft.CreatedUtc);
        Assert.Equal(["slow-back"], Assert.Single(_drafts.Store).Answers.Choices);
    }

    [Fact]
    public async Task Retry_OfAnAppliedCreate_ReturnsIt_AndWritesNothing()
    {
        var op = Guid.NewGuid();
        var first = await Save(Turnovers, null, op);

        var retry = await Save(Turnovers, null, op);

        Assert.Equal(StretchReviewSaveStatus.AlreadySaved, retry.Status);
        Assert.Equal(first.Draft!.Version, retry.Draft!.Version);
        Assert.Single(_drafts.Store);
        Assert.Equal(1, _drafts.Writes);
    }

    [Fact]
    public async Task Retry_OfAnAppliedUpdate_IsRecognized_EvenThoughItsExpectedVersionIsNowOld()
    {
        await Save(Turnovers, null);
        var op = Guid.NewGuid();
        await Save(SlowBack, expectedVersion: 1, operationId: op); // applied; response lost

        var retry = await Save(SlowBack, expectedVersion: 1, operationId: op);

        Assert.Equal(StretchReviewSaveStatus.AlreadySaved, retry.Status);
        Assert.Equal(2, retry.Draft!.Version);
        Assert.Equal(2, _drafts.Writes);
    }

    [Fact]
    public async Task Retry_AfterSomeoneElseSaved_IsAConflict_AndNeverOverwritesTheNewerSave()
    {
        await Save(Turnovers, null);
        var op = Guid.NewGuid();
        await Save(SlowBack, expectedVersion: 1, operationId: op); // ours: v2, response lost
        await Save(new StretchAnswers { NotSure = true }, expectedVersion: 2); // theirs: v3

        var retry = await Save(SlowBack, expectedVersion: 1, operationId: op);

        Assert.Equal(StretchReviewSaveStatus.DraftConflict, retry.Status);
        Assert.Equal(3, retry.Draft!.Version);
        Assert.True(Assert.Single(_drafts.Store).Answers.NotSure);
    }

    [Fact]
    public async Task ReusedOperationId_WithDifferentContent_IsRefused()
    {
        var op = Guid.NewGuid();
        await Save(Turnovers, null, op);

        var reused = await Save(SlowBack, null, op);

        Assert.Equal(StretchReviewSaveStatus.OperationIdReused, reused.Status);
        Assert.Equal(["turnovers"], Assert.Single(_drafts.Store).Answers.Choices);
    }

    [Fact]
    public async Task StaleVersion_IsADraftConflict_WithTheNewerVersion_AndWritesNothing()
    {
        await Save(Turnovers, null);
        await Save(SlowBack, expectedVersion: 1); // someone else: v2

        var mine = await Save(new StretchAnswers { NotSure = true }, expectedVersion: 1);

        Assert.Equal(StretchReviewSaveStatus.DraftConflict, mine.Status);
        Assert.Equal(2, mine.Draft!.Version);
        Assert.Equal(2, _drafts.Writes);

        // Replacing their version is an explicit save naming it.
        var replaced = await Save(new StretchAnswers { NotSure = true }, expectedVersion: 2);
        Assert.Equal(StretchReviewSaveStatus.Updated, replaced.Status);
        Assert.Equal(3, replaced.Draft!.Version);
    }

    [Fact]
    public async Task FirstSave_WhenSomeoneAlreadySaved_IsADraftConflict()
    {
        await Save(Turnovers, null);

        var mine = await Save(SlowBack, expectedVersion: null);

        Assert.Equal(StretchReviewSaveStatus.DraftConflict, mine.Status);
        Assert.Equal(1, mine.Draft!.Version);
    }

    [Fact]
    public async Task CorrectionBetweenPreviewAndSave_IsEvidenceChanged_AndWritesNothing()
    {
        var previewed = await CurrentFingerprint();
        Replace(_q3.Corrected(_q3.Entry with { HomeScore = 57 }, DateTime.UtcNow));

        var result = await Save(Turnovers, null, fingerprint: previewed);

        Assert.Equal(StretchReviewSaveStatus.EvidenceChanged, result.Status);
        Assert.Equal(2, result.Current!.Evidence!.To.Revision);
        Assert.Equal(57, result.Current.Evidence.To.HomeScore);
        Assert.NotEqual(previewed, result.Current.Fingerprint);
        Assert.Empty(_drafts.Store);
    }

    [Fact]
    public async Task VerificationOrNewObservation_BetweenPreviewAndSave_IsEvidenceChanged()
    {
        var previewed = await CurrentFingerprint();
        Replace(_q1.Verified(DateTime.UtcNow));
        Assert.Equal(StretchReviewSaveStatus.EvidenceChanged, (await Save(Turnovers, null, fingerprint: previewed)).Status);

        previewed = await CurrentFingerprint();
        AddObservation("Jon", "We stopped running our sets.");
        Assert.Equal(StretchReviewSaveStatus.EvidenceChanged, (await Save(Turnovers, null, fingerprint: previewed)).Status);
        Assert.Empty(_drafts.Store);
    }

    [Fact]
    public async Task RefreshFlow_SavedDraftKeepsItsEvidence_UntilAnExplicitSaveWithTheNewEvidence()
    {
        var saved = (await Save(SlowBack, null)).Draft!;
        AddObservation("Jon", "We stopped running our sets.");

        var reopened = await _sut.GetPairAsync(_game, _q1.Id, _q3.Id);
        Assert.Equal(StretchEvidenceStatus.Changed, reopened.Current!.StatusOf(reopened.Saved!));
        Assert.Empty(reopened.Saved!.Evidence.Observations);
        Assert.Single(reopened.Current.Evidence!.Observations);

        var refreshed = await Save(reopened.Saved.Answers, expectedVersion: 1, fingerprint: reopened.Current.Fingerprint);

        Assert.Equal(StretchReviewSaveStatus.Updated, refreshed.Status);
        Assert.True(refreshed.Draft!.Answers.SameAs(saved.Answers));
        Assert.Single(refreshed.Draft.Evidence.Observations);
        var after = await _sut.GetPairAsync(_game, _q1.Id, _q3.Id);
        Assert.Equal(StretchEvidenceStatus.Current, after.Current!.StatusOf(after.Saved!));
    }

    // ---- A change committing after the service's checks, before the write ----
    // (BeforeWrite runs inside the repository write, after every service check; the
    // write's evidence guard then sees the change.)

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorrectionAfterTheChecks_IsEvidenceChanged_AndWritesNothing(bool update)
    {
        int? expected = update ? (await Save(SlowBack, null)).Draft!.Version : null;
        var reviewed = await CurrentFingerprint();
        var writes = _drafts.Writes;
        _drafts.BeforeWrite = _ => Replace(_q3.Corrected(_q3.Entry with { HomeScore = 57 }, DateTime.UtcNow));

        var result = await Save(Turnovers, expected, fingerprint: reviewed);

        Assert.Equal(StretchReviewSaveStatus.EvidenceChanged, result.Status);
        Assert.Equal(57, result.Current!.Evidence!.To.HomeScore);
        Assert.NotEqual(reviewed, result.Current.Fingerprint);
        Assert.Equal(writes, _drafts.Writes);
        if (update)
        {
            Assert.Equal(1, result.Draft!.Version);
            Assert.True(_drafts.Store.Single().Answers.SameAs(SlowBack.Normalized()));
        }
        else
        {
            Assert.Empty(_drafts.Store);
        }
    }

    [Fact]
    public async Task VerificationOrObservationAfterTheChecks_IsEvidenceChanged()
    {
        var reviewed = await CurrentFingerprint();
        _drafts.BeforeWrite = _ => Replace(_q1.Verified(DateTime.UtcNow));
        Assert.Equal(StretchReviewSaveStatus.EvidenceChanged, (await Save(Turnovers, null, fingerprint: reviewed)).Status);

        reviewed = await CurrentFingerprint();
        _drafts.BeforeWrite = _ => AddObservation("Maria", "Box out!");
        var result = await Save(Turnovers, null, fingerprint: reviewed);
        Assert.Equal(StretchReviewSaveStatus.EvidenceChanged, result.Status);
        Assert.Contains(result.Current!.Evidence!.Observations, o => o.AuthorName == "Maria");
        Assert.Empty(_drafts.Store);
    }

    [Fact]
    public async Task DeletionAfterTheChecks_IsCheckpointMissing_AndWritesNothing()
    {
        var reviewed = await CurrentFingerprint();
        _drafts.BeforeWrite = _ => _checkpoints.Store.RemoveAll(c => c.Id == _q3.Id);

        var result = await Save(Turnovers, null, fingerprint: reviewed);

        Assert.Equal(StretchReviewSaveStatus.CheckpointMissing, result.Status);
        Assert.Equal([_q3.Id], result.Current!.MissingCheckpointIds);
        Assert.Empty(_drafts.Store);
    }

    // Both a save and an evidence change committed after the checks: reported in the
    // order the checks use - the newer saved version first.
    [Fact]
    public async Task EvidenceChangeAndAnotherSaveAfterTheChecks_IsADraftConflict()
    {
        var saved = (await Save(SlowBack, null)).Draft!;
        var reviewed = saved.EvidenceFingerprint;
        _drafts.BeforeWrite = d =>
        {
            d.Store[0] = saved with { Version = 2, Answers = new StretchAnswers { NotSure = true }, LastOperationId = Guid.NewGuid() };
            AddObservation("Maria", "Box out!");
        };

        var result = await Save(Turnovers, expectedVersion: 1, fingerprint: reviewed);

        Assert.Equal(StretchReviewSaveStatus.DraftConflict, result.Status);
        Assert.Equal(2, result.Draft!.Version);
        Assert.True(result.Draft.Answers.NotSure);
    }

    [Fact]
    public async Task GameRemovedAfterTheChecks_IsSessionNotFound()
    {
        var reviewed = await CurrentFingerprint();
        _drafts.BeforeWrite = _ => _sessions.Store.Remove(_game);

        Assert.Equal(StretchReviewSaveStatus.SessionNotFound, (await Save(Turnovers, null, fingerprint: reviewed)).Status);
        Assert.Empty(_drafts.Store);
    }

    [Fact]
    public async Task DeletedCheckpoint_KeepsTheSavedDraftReadable_AndRefusesSaves()
    {
        var saved = (await Save(Turnovers, null)).Draft!;
        var fingerprint = saved.EvidenceFingerprint;
        _checkpoints.Store.RemoveAll(c => c.Id == _q3.Id);

        var reopened = await _sut.GetPairAsync(_game, _q3.Id, _q1.Id);
        Assert.Equal(StretchReviewPairStatus.Found, reopened.Status);
        Assert.Equal(saved.Id, reopened.Saved!.Id);
        Assert.Equal(55, reopened.Saved.Evidence.To.HomeScore);
        Assert.False(reopened.Current!.Available);
        Assert.Equal([_q3.Id], reopened.Current.MissingCheckpointIds);
        Assert.Equal(StretchEvidenceStatus.CheckpointMissing, reopened.Current.StatusOf(reopened.Saved));

        var result = await Save(SlowBack, expectedVersion: 1, fingerprint: fingerprint);
        Assert.Equal(StretchReviewSaveStatus.CheckpointMissing, result.Status);
        Assert.Equal(["turnovers"], Assert.Single(_drafts.Store).Answers.Choices);
    }

    [Fact]
    public async Task LostCreateRace_ToAnotherSave_IsADraftConflict()
    {
        var other = Guid.NewGuid();
        var fingerprint = await CurrentFingerprint();
        _drafts.BeforeWrite = repo => repo.Store.Add(new StretchReviewDraft
        {
            Id = Guid.NewGuid(),
            GameSessionId = _game,
            Pair = StretchPair.Of(_q1.Id, _q3.Id),
            Version = 1,
            Answers = SlowBack.Normalized(),
            Evidence = _drafts.Store.FirstOrDefault()?.Evidence ?? StretchEvidenceFor(),
            EvidenceFingerprint = fingerprint,
            CreatedUtc = DateTime.UtcNow,
            SavedUtc = DateTime.UtcNow,
            LastOperationId = other
        });

        var mine = await Save(Turnovers, null, fingerprint: fingerprint);

        Assert.Equal(StretchReviewSaveStatus.DraftConflict, mine.Status);
        Assert.Equal(other, mine.Draft!.LastOperationId);
        Assert.Single(_drafts.Store);
    }

    [Fact]
    public async Task LostCreateRace_ToARetryOfTheSameSave_IsAlreadySaved()
    {
        var op = Guid.NewGuid();
        var fingerprint = await CurrentFingerprint();
        _drafts.BeforeWrite = repo => repo.Store.Add(new StretchReviewDraft
        {
            Id = Guid.NewGuid(),
            GameSessionId = _game,
            Pair = StretchPair.Of(_q1.Id, _q3.Id),
            Version = 1,
            Answers = Turnovers.Normalized(),
            Evidence = StretchEvidenceFor(),
            EvidenceFingerprint = fingerprint,
            CreatedUtc = DateTime.UtcNow,
            SavedUtc = DateTime.UtcNow,
            LastOperationId = op
        });

        var mine = await Save(Turnovers, null, op, fingerprint);

        Assert.Equal(StretchReviewSaveStatus.AlreadySaved, mine.Status);
        Assert.Single(_drafts.Store);
    }

    [Fact]
    public async Task LostUpdateRace_IsADraftConflict_WithTheWinner()
    {
        await Save(Turnovers, null);
        var fingerprint = await CurrentFingerprint();
        _drafts.BeforeWrite = repo => repo.Store[0] = repo.Store[0] with { Version = 2, Answers = SlowBack.Normalized(), LastOperationId = Guid.NewGuid() };

        var mine = await Save(new StretchAnswers { NotSure = true }, expectedVersion: 1, fingerprint: fingerprint);

        Assert.Equal(StretchReviewSaveStatus.DraftConflict, mine.Status);
        Assert.Equal(2, mine.Draft!.Version);
        Assert.Equal(["slow-back"], _drafts.Store[0].Answers.Choices);
    }

    [Fact]
    public async Task List_ReportsEachDraftsEvidenceStatus()
    {
        var q2 = _checkpoints.Store.Single(c => c.Entry.Timing.CurrentPeriod == 2);
        await Save(Turnovers, null); // q1-q3
        var fp12 = await CurrentFingerprint(_q1.Id, q2.Id);
        await _sut.SaveAsync(_game, _q1.Id, q2.Id, new StretchReviewSave(Guid.NewGuid(), null, fp12, Turnovers));
        var fp23 = await CurrentFingerprint(q2.Id, _q3.Id);
        await _sut.SaveAsync(_game, q2.Id, _q3.Id, new StretchReviewSave(Guid.NewGuid(), null, fp23, Turnovers));

        Replace(q2.Verified(DateTime.UtcNow));            // changes q1-q2 and q2-q3
        _checkpoints.Store.RemoveAll(c => c.Id == _q3.Id); // q2-q3 and q1-q3 now missing

        var items = await _sut.ListAsync(_game);

        Assert.Equal(3, items!.Count);
        var byPair = items.ToDictionary(i => i.Draft.Pair, i => i.Status);
        Assert.Equal(StretchEvidenceStatus.CheckpointMissing, byPair[StretchPair.Of(_q1.Id, _q3.Id)]);
        Assert.Equal(StretchEvidenceStatus.Changed, byPair[StretchPair.Of(_q1.Id, q2.Id)]);
        Assert.Equal(StretchEvidenceStatus.CheckpointMissing, byPair[StretchPair.Of(q2.Id, _q3.Id)]);

        Assert.Null(await _sut.ListAsync(Guid.NewGuid()));
        Assert.Empty((await _sut.ListAsync(NewGame()))!);
    }

    [Fact]
    public async Task List_CurrentDraft_IsCurrent()
    {
        await Save(Turnovers, null);
        Assert.Equal(StretchEvidenceStatus.Current, Assert.Single((await _sut.ListAsync(_game))!).Status);
    }

    [Fact]
    public async Task InvalidAnswers_AreRejected_BeforeAnythingIsRead()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sut.SaveAsync(_game, _q1.Id, _q3.Id, new StretchReviewSave(Guid.NewGuid(), null, "x", new StretchAnswers { Choices = ["nope"] })));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sut.SaveAsync(_game, _q1.Id, _q3.Id, new StretchReviewSave(Guid.Empty, null, "x", Turnovers)));
        Assert.Equal(StretchReviewSaveStatus.SameCheckpoint,
            (await _sut.SaveAsync(_game, _q1.Id, _q1.Id, new StretchReviewSave(Guid.NewGuid(), null, "x", Turnovers))).Status);
        Assert.Equal(StretchReviewSaveStatus.SessionNotFound,
            (await _sut.SaveAsync(Guid.NewGuid(), _q1.Id, _q3.Id, new StretchReviewSave(Guid.NewGuid(), null, "x", Turnovers))).Status);
    }

    private StretchEvidence StretchEvidenceFor() =>
        _sut.GetPairAsync(_game, _q1.Id, _q3.Id).GetAwaiter().GetResult().Current!.Evidence!;
}
