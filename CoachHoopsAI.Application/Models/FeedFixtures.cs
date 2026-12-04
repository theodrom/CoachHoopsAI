namespace CoachHoopsAI.Application.Models
{
    // A fixture (game) as a feed provider reports it, for the read-only fixture preview.
    // Nothing here is stored or imported: checkpoints stay manual.
    //
    // Unknown stays unknown: a score is null before play (providers report 0-0 for a game
    // that has not started), and Period/Clock are null when the provider gives none.
    public sealed record FeedFixture
    {
        public required string FixtureId { get; init; }
        public DateOnly? Date { get; init; }
        public DateTime? ScheduledStartUtc { get; init; }
        public required FeedTeam Home { get; init; }
        public required FeedTeam Away { get; init; }
        public int? HomeScore { get; init; }
        public int? AwayScore { get; init; }

        // 1-4 regulation quarters, 5+ overtime (5 = OT1). Null before play.
        public int? Period { get; init; }

        // Game clock in the period as the provider gives it ("3:44"); null when not available
        // (before play, at a break, after the game).
        public string? Clock { get; init; }

        public FeedFixtureState State { get; init; }

        // The provider's own status text, e.g. "7:00 pm ET", "3rd Qtr", "Halftime", "Final".
        public string ProviderStatus { get; init; } = "";

        // No further change is expected: final, postponed, canceled or abandoned.
        public bool IsSettled => State is FeedFixtureState.Final or FeedFixtureState.Postponed
            or FeedFixtureState.Canceled or FeedFixtureState.Abandoned;
    }

    public sealed record FeedTeam(string Name, string Abbreviation);

    public enum FeedFixtureState
    {
        Scheduled,
        InProgress,
        Final,
        Postponed,
        Canceled,
        Delayed,
        Suspended,
        Abandoned,
        Unknown
    }

    // What an integration's call produced. Nothing in it ever carries a credential.
    public enum FeedFetchStatus
    {
        Ok,

        // No credentials configured for the provider; nothing was sent.
        CredentialsMissing,

        // The mapping's external competition id is not one this integration serves; nothing
        // was sent.
        CompetitionNotSupported,

        // The provider has no such fixture (or the id cannot be one of its ids).
        NotFound,

        // The provider answered 429, now or recently (RetryAfter says when to try again).
        // While that wait lasts, no request is sent.
        RateLimited,

        // The provider refused the key, or its tier has no access (401/403).
        KeyRejected,

        // Any other failure: timeout, network error, redirect, 5xx, or an unreadable answer.
        Unavailable
    }

    public sealed record FeedFetch<T>(FeedFetchStatus Status, T? Value = default, TimeSpan? RetryAfter = null)
    {
        public static FeedFetch<T> Of(FeedFetchStatus status, TimeSpan? retryAfter = null) => new(status, default, retryAfter);
    }

    public enum FixturePreviewStatus
    {
        Ok,
        MappingNotFound,
        ProviderNotConfigured,
        NoIntegration,
        CredentialsMissing,
        CompetitionNotSupported,
        FixtureNotFound,
        RateLimited,
        ProviderRejectedKey,
        ProviderUnavailable
    }

    // RetrievedUtc: when this server last got a successful answer for the request (Ok only).
    public sealed record FixturePreviewResult<T>(
        FixturePreviewStatus Status, T? Value = default, DateTime? RetrievedUtc = null, TimeSpan? RetryAfter = null);
}
