using System.Collections.Concurrent;

namespace CoachHoopsAI.Infrastructure.CompetitionFeeds
{
    // Respects a provider's HTTP 429 across every owner and browser tab on this server:
    // after a 429 nothing more is sent to that provider until the wait is over, and callers
    // are told how long is left. Singleton, in memory.
    public sealed class FeedRateLimitGate(TimeProvider clock)
    {
        // When the provider sends no usable Retry-After (BALLDONTLIE documents none).
        public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(60);

        // A Retry-After longer than this is capped, so one odd header cannot stop the
        // preview for hours.
        public static readonly TimeSpan MaximumWait = TimeSpan.FromMinutes(5);

        private readonly ConcurrentDictionary<string, DateTimeOffset> _blockedUntil = new(StringComparer.Ordinal);

        // The time left before the provider may be called again, or null when it may be now.
        public TimeSpan? Remaining(string providerId)
        {
            if (!_blockedUntil.TryGetValue(providerId, out var until))
                return null;
            var left = until - clock.GetUtcNow();
            return left > TimeSpan.Zero ? left : null;
        }

        // Records a 429 and returns the wait that now applies.
        public TimeSpan Block(string providerId, TimeSpan? retryAfter)
        {
            var wait = retryAfter is { } r && r > TimeSpan.Zero ? (r > MaximumWait ? MaximumWait : r) : DefaultWait;
            var until = clock.GetUtcNow() + wait;
            _blockedUntil.AddOrUpdate(providerId, until, (_, existing) => existing > until ? existing : until);
            return Remaining(providerId) ?? wait;
        }
    }
}
