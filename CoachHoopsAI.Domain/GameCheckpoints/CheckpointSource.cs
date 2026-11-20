namespace CoachHoopsAI.Domain.GameCheckpoints
{
    // How a checkpoint was first captured. Persisted by name (not ordinal). It records
    // the capture action only - correcting a checkpoint later never changes it.
    public enum CheckpointSource
    {
        // "Save checkpoint": any period and clock the coach chooses.
        Manual,

        // "Confirm period end": a 0:00 checkpoint for the selected period, saved as
        // part of confirming that the period is over.
        PeriodEnd
    }
}
