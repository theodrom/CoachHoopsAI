using CoachHoopsAI.Domain.CompetitionFeeds;
using CoachHoopsAI.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CoachHoopsAI.Persistence
{
    public sealed class CoachHoopsAIDbContext : DbContext
    {
        public CoachHoopsAIDbContext(DbContextOptions<CoachHoopsAIDbContext> options) : base(options) { }

        public DbSet<AnalysisRecordEntity> Analyses => Set<AnalysisRecordEntity>();
        public DbSet<GameSessionEntity> GameSessions => Set<GameSessionEntity>();
        public DbSet<GameCheckpointEntity> GameCheckpoints => Set<GameCheckpointEntity>();
        public DbSet<GameObservationEntity> GameObservations => Set<GameObservationEntity>();
        public DbSet<StretchReviewDraftEntity> StretchReviewDrafts => Set<StretchReviewDraftEntity>();
        public DbSet<GameSummaryEntity> GameSummaries => Set<GameSummaryEntity>();
        public DbSet<CompetitionFeedMappingEntity> CompetitionFeedMappings => Set<CompetitionFeedMappingEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var e = modelBuilder.Entity<AnalysisRecordEntity>();

            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CreatedUtc);
            e.HasIndex(x => x.TeamName);
            e.HasIndex(x => x.GameDate);

            e.Property(x => x.Level).IsRequired().HasMaxLength(32);
            e.Property(x => x.AppliedRulesProfile).IsRequired().HasMaxLength(128);
            e.Property(x => x.RequestedRulesProfile).HasMaxLength(128);

            e.Property(x => x.TeamName).HasMaxLength(128);
            e.Property(x => x.OpponentName).HasMaxLength(128);

            e.Property(x => x.RulesetVersion).IsRequired().HasMaxLength(32);
            e.Property(x => x.PromptVersion).IsRequired().HasMaxLength(32);
            e.Property(x => x.AiModel).IsRequired().HasMaxLength(64);

            // Snapshots as TEXT
            e.Property(x => x.InputJson).IsRequired();
            e.Property(x => x.ProblemTagsJson).IsRequired();
            e.Property(x => x.DiagnosticsJson).IsRequired();
            e.Property(x => x.SuggestionsJson).IsRequired();

            ConfigureGameSessions(modelBuilder);
            ConfigureGameCheckpoints(modelBuilder);
            ConfigureGameObservations(modelBuilder);
            ConfigureStretchReviewDrafts(modelBuilder);
            ConfigureGameSummaries(modelBuilder);
            ConfigureCompetitionFeedMappings(modelBuilder);
        }

        private static void ConfigureGameSessions(ModelBuilder modelBuilder)
        {
            var g = modelBuilder.Entity<GameSessionEntity>();

            g.ToTable("GameSessions");
            g.HasKey(x => x.Id);
            g.HasIndex(x => x.GameDate);
            g.HasIndex(x => x.CreatedUtc);

            // datetime2 does not store DateTimeKind; mark values read back as UTC so they
            // serialize with a "Z" exactly like the values returned on create.
            g.Property(x => x.CreatedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            g.Property(x => x.UpdatedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

            // Lengths match the API validator limits.
            g.Property(x => x.HomeTeamName).IsRequired().HasMaxLength(80);
            g.Property(x => x.AwayTeamName).IsRequired().HasMaxLength(80);

            // Enums are stored by name, not ordinal, so a stored role or status can
            // never change meaning if a member is added later.
            g.Property(x => x.MyTeamSide).IsRequired().HasConversion<string>().HasMaxLength(16);
            g.Property(x => x.NeutralSite).IsRequired().HasConversion<string>().HasMaxLength(16);

            g.Property(x => x.GameFormatName).HasMaxLength(80);
            g.Property(x => x.Competition).HasMaxLength(120);
            g.Property(x => x.Season).HasMaxLength(20);
            g.Property(x => x.VenueName).HasMaxLength(120);
            g.Property(x => x.City).HasMaxLength(80);

            // Primitive collection: EF stores it as a JSON array in a text column.
            g.Property(x => x.Officials).IsRequired();

            // M4B. FormatLocked is a concurrency token: a details update only commits
            // if the lock is still in the state its format-lock check observed.
            g.Property(x => x.FormatLocked).IsConcurrencyToken();
        }

        private static void ConfigureGameCheckpoints(ModelBuilder modelBuilder)
        {
            var c = modelBuilder.Entity<GameCheckpointEntity>();

            c.ToTable("GameCheckpoints");
            c.HasKey(x => x.Id);

            c.HasOne<GameSessionEntity>()
                .WithMany()
                .HasForeignKey(x => x.GameSessionId)
                .OnDelete(DeleteBehavior.Cascade);

            // One checkpoint per game, period, and clock - enforced here so that two
            // concurrent saves can never both commit. Also serves the game-order read.
            c.HasIndex(x => new { x.GameSessionId, x.Period, x.ClockRemainingSeconds }).IsUnique();

            c.Property(x => x.Source).IsRequired().HasConversion<string>().HasMaxLength(16);

            c.Property(x => x.CreatedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            c.Property(x => x.CorrectedUtc).HasConversion(
                v => v,
                v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

            // Staff review. Revision is a concurrency token: a correction commits only
            // if the stored revision is still the one it was made from.
            c.Property(x => x.Revision).IsConcurrencyToken();
            c.Property(x => x.VerifiedUtc).HasConversion(
                v => v,
                v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);

            c.ComplexProperty(x => x.HomeStats);
            c.ComplexProperty(x => x.AwayStats);
        }

        // Staff review: append-only observations about a game.
        private static void ConfigureGameObservations(ModelBuilder modelBuilder)
        {
            var o = modelBuilder.Entity<GameObservationEntity>();

            o.ToTable("GameObservations");
            o.HasKey(x => x.Id);

            o.HasOne<GameSessionEntity>()
                .WithMany()
                .HasForeignKey(x => x.GameSessionId)
                .OnDelete(DeleteBehavior.Cascade);

            // Serves the per-game, oldest-first read.
            o.HasIndex(x => new { x.GameSessionId, x.CreatedUtc });

            // One observation per submission: a retried POST (same OperationId) can
            // never store a duplicate, even when two retries race.
            o.HasIndex(x => new { x.GameSessionId, x.OperationId }).IsUnique();

            // Lengths match the API validator limits.
            o.Property(x => x.AuthorName).IsRequired().HasMaxLength(80);
            o.Property(x => x.Text).IsRequired().HasMaxLength(4000);

            o.Property(x => x.CreatedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        }

        // Guided stretch review: one shared saved draft per game and checkpoint pair.
        private static void ConfigureStretchReviewDrafts(ModelBuilder modelBuilder)
        {
            var d = modelBuilder.Entity<StretchReviewDraftEntity>();

            d.ToTable("StretchReviewDrafts");
            d.HasKey(x => x.Id);

            d.HasOne<GameSessionEntity>()
                .WithMany()
                .HasForeignKey(x => x.GameSessionId)
                .OnDelete(DeleteBehavior.Cascade);

            // No foreign key to the checkpoints: a draft outlives a deleted checkpoint
            // and stays readable from its saved evidence.

            // One draft per game and pair (stored in StretchPair order), so two first
            // saves of the same pair can never both commit.
            d.HasIndex(x => new { x.GameSessionId, x.FirstCheckpointId, x.SecondCheckpointId }).IsUnique();

            d.Property(x => x.Version).IsConcurrencyToken();
            d.Property(x => x.AnswersJson).IsRequired();
            d.Property(x => x.EvidenceJson).IsRequired();
            d.Property(x => x.EvidenceFingerprint).IsRequired().HasMaxLength(64);

            d.Property(x => x.CreatedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            d.Property(x => x.SavedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        }

        // Post-game summary: one saved summary per game.
        private static void ConfigureGameSummaries(ModelBuilder modelBuilder)
        {
            var s = modelBuilder.Entity<GameSummaryEntity>();

            s.ToTable("GameSummaries");
            s.HasKey(x => x.Id);

            s.HasOne<GameSessionEntity>()
                .WithMany()
                .HasForeignKey(x => x.GameSessionId)
                .OnDelete(DeleteBehavior.Cascade);

            // One summary per game, so two first saves can never both commit.
            s.HasIndex(x => x.GameSessionId).IsUnique();

            s.Property(x => x.Version).IsConcurrencyToken();
            s.Property(x => x.Generator).IsRequired().HasMaxLength(32);
            s.Property(x => x.EvidenceJson).IsRequired();
            s.Property(x => x.EvidenceFingerprint).IsRequired().HasMaxLength(64);
            s.Property(x => x.DocumentJson).IsRequired();
            s.Property(x => x.VerificationJson).IsRequired();

            s.Property(x => x.CreatedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            s.Property(x => x.SavedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        }

        // Competition feeds (first slice): owner-managed mappings of a competition to a
        // configured feed provider's competition. Identifiers only - no endpoint, host or
        // credential is ever stored.
        private static void ConfigureCompetitionFeedMappings(ModelBuilder modelBuilder)
        {
            var m = modelBuilder.Entity<CompetitionFeedMappingEntity>();

            m.ToTable("CompetitionFeedMappings");
            m.HasKey(x => x.Id);

            // One mapping per provider competition and season ("" = no season), so two
            // adds of the same key can never both commit.
            m.HasIndex(x => new { x.ProviderId, x.ExternalCompetitionId, x.Season }).IsUnique();

            // Lengths match CompetitionFeedRules and the API validator.
            m.Property(x => x.CompetitionName).IsRequired().HasMaxLength(CompetitionFeedRules.CompetitionNameMaxLength);
            m.Property(x => x.Country).IsRequired().HasMaxLength(CompetitionFeedRules.CountryMaxLength);
            m.Property(x => x.Season).IsRequired().HasMaxLength(CompetitionFeedRules.SeasonMaxLength);
            m.Property(x => x.ProviderId).IsRequired().HasMaxLength(CompetitionFeedRules.ProviderIdMaxLength);
            m.Property(x => x.ExternalCompetitionId).IsRequired().HasMaxLength(CompetitionFeedRules.ExternalCompetitionIdMaxLength);
            m.Property(x => x.Version).IsConcurrencyToken();

            m.Property(x => x.CreatedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
            m.Property(x => x.UpdatedUtc).HasConversion(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        }
    }
}
