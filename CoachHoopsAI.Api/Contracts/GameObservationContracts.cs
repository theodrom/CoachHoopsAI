using CoachHoopsAI.Domain.GameObservations;

namespace CoachHoopsAI.Api.Contracts
{
    // POST /api/game-sessions/{sessionId}/observations (staff review).
    public class GameObservationRequest
    {
        // Required: a client-generated id for this submission (a new GUID per
        // observation the writer submits), repeated unchanged when the same submission
        // is retried. A retry returns the original observation (200) instead of
        // storing a duplicate.
        public Guid? OperationId { get; set; }

        // The writer's name as they enter it. Not authenticated: it is stored and
        // returned as typed, and always reported with AuthorVerified = false.
        public string? AuthorName { get; set; }

        public string? Text { get; set; }
    }

    public class GameObservationResponse
    {
        public Guid Id { get; set; }
        public Guid GameSessionId { get; set; }

        // The submission's client-generated id, as sent.
        public Guid OperationId { get; set; }

        public string AuthorName { get; set; } = "";

        // Always false: there is no staff sign-in yet, so AuthorName is self-declared.
        // Clients must not present it as a verified identity.
        public bool AuthorVerified { get; set; }

        public string Text { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
    }

    public static class GameObservationMappings
    {
        public static GameObservationResponse ToResponse(this GameObservation observation)
        {
            ArgumentNullException.ThrowIfNull(observation);
            return new GameObservationResponse
            {
                Id = observation.Id,
                GameSessionId = observation.GameSessionId,
                OperationId = observation.OperationId,
                AuthorName = observation.AuthorName,
                AuthorVerified = false,
                Text = observation.Text,
                CreatedUtc = observation.CreatedUtc
            };
        }
    }
}
