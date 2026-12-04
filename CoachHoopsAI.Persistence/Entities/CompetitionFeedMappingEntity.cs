namespace CoachHoopsAI.Persistence.Entities
{
    // One competition feed mapping (Competition Feeds, first slice). Identifiers only: the
    // provider's endpoint and credentials are server configuration, never stored here.
    public sealed class CompetitionFeedMappingEntity
    {
        public Guid Id { get; set; }
        public string CompetitionName { get; set; } = "";
        public string Country { get; set; } = "";

        // "" when the mapping has no season (the domain's null), so the unique index treats
        // "no season" as one value on every database.
        public string Season { get; set; } = "";

        public string ProviderId { get; set; } = "";
        public string ExternalCompetitionId { get; set; } = "";
        public bool Enabled { get; set; }
        public int Version { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime UpdatedUtc { get; set; }
    }
}
