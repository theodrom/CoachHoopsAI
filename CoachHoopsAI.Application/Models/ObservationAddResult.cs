using CoachHoopsAI.Domain.GameObservations;

namespace CoachHoopsAI.Application.Models
{
    // Result of IGameObservationRepository.AddAsync.
    public enum ObservationWriteStatus
    {
        Added,

        // The game already has an observation with this OperationId.
        OperationExists
    }

    public enum ObservationAddStatus
    {
        // A new observation was stored.
        Added,

        // This submission was already stored (a retry). Observation is the original;
        // nothing new was stored.
        AlreadyAdded,

        // The OperationId already belongs to an observation with different content.
        // Nothing was stored; Observation is the existing one. A new submission needs
        // a new OperationId.
        OperationIdReused,

        SessionNotFound
    }

    public sealed record ObservationAddResult(ObservationAddStatus Status, GameObservation? Observation = null);
}
