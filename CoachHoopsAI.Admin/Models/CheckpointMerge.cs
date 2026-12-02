using CoachHoopsAI.Admin.Helpers;

namespace CoachHoopsAI.Admin.Models;

/// <summary>
/// Three-way merge of a stale correction: the checkpoint as the coach opened it, as it
/// is recorded now (someone else corrected it meanwhile), and the coach's draft.
/// Per field:
/// <list type="bullet">
/// <item>the coach did not change it - the recorded value is kept;</item>
/// <item>only the coach changed it - their edit is carried forward;</item>
/// <item>both changed it to the same value - that value is kept;</item>
/// <item>both changed it to different values - a conflict the coach must resolve
/// explicitly (<see cref="Field.Choose"/>) before a draft can be built.</item>
/// </list>
/// The moment (period and clock) is one field, so a merge never combines one coach's
/// period with the other's clock. The merge only prepares a draft: it is shown to the
/// coach and saved through the normal correction path, with full validation, on the
/// recorded revision.
/// </summary>
public sealed class CheckpointMerge
{
    public enum Outcome
    {
        /// <summary>Nobody changed it.</summary>
        Unchanged,
        /// <summary>Only the other correction changed it: the recorded value is kept.</summary>
        RecordedOnly,
        /// <summary>Only the coach changed it: their edit is kept.</summary>
        YoursOnly,
        /// <summary>Both changed it to the same value.</summary>
        SameChange,
        /// <summary>Both changed it to different values: the coach must choose.</summary>
        Conflict
    }

    public enum Side { Recorded, Yours }

    public sealed class Field
    {
        private readonly Action<CheckpointFormModel> _applyYours;

        internal Field(string key, string label, (string Key, string Text) opened, (string Key, string Text) recorded,
            (string Key, string Text) yours, Action<CheckpointFormModel> applyYours)
        {
            Key = key;
            Label = label;
            Opened = opened.Text;
            Recorded = recorded.Text;
            Yours = yours.Text;
            _applyYours = applyYours;

            var yoursChanged = yours.Key != opened.Key;
            var recordedChanged = recorded.Key != opened.Key;
            Outcome = (yoursChanged, recordedChanged) switch
            {
                (false, false) => Outcome.Unchanged,
                (false, true) => Outcome.RecordedOnly,
                (true, false) => Outcome.YoursOnly,
                _ => yours.Key == recorded.Key ? Outcome.SameChange : Outcome.Conflict
            };
        }

        public string Key { get; }
        public string Label { get; }
        public string Opened { get; }
        public string Recorded { get; }
        public string Yours { get; }
        public Outcome Outcome { get; }

        /// <summary>For a <see cref="Outcome.Conflict"/>: the side the coach chose, if any.</summary>
        public Side? Choice { get; private set; }

        public bool IsResolved => Outcome != Outcome.Conflict || Choice.HasValue;

        /// <summary>Which value the draft takes, or null while a conflict is unresolved.</summary>
        public Side? Result => Outcome switch
        {
            Outcome.YoursOnly => Side.Yours,
            Outcome.Conflict => Choice,
            _ => Side.Recorded // equal to yours for Unchanged and SameChange
        };

        public string? ResultText => Result switch
        {
            Side.Yours => Yours,
            Side.Recorded => Recorded,
            _ => null
        };

        public void Choose(Side side)
        {
            if (Outcome != Outcome.Conflict)
                throw new InvalidOperationException("Only a conflicting field needs a choice.");
            Choice = side;
        }

        internal void ApplyYours(CheckpointFormModel draft) => _applyYours(draft);
    }

    private CheckpointMerge(GameCheckpointDto opened, GameCheckpointDto recorded, IReadOnlyList<Field> fields)
    {
        Opened = opened;
        Recorded = recorded;
        Fields = fields;
    }

    public GameCheckpointDto Opened { get; }

    /// <summary>The current checkpoint; a draft built from this merge is saved on its revision.</summary>
    public GameCheckpointDto Recorded { get; }

    /// <summary>Every field, in form order.</summary>
    public IReadOnlyList<Field> Fields { get; }

    /// <summary>The fields that differ between any of the three versions.</summary>
    public IEnumerable<Field> ChangedFields => Fields.Where(f => f.Outcome != Outcome.Unchanged);

    public IEnumerable<Field> Conflicts => Fields.Where(f => f.Outcome == Outcome.Conflict);

    public bool AllResolved => Fields.All(f => f.IsResolved);

    /// <param name="yours">The coach's draft. Copied: later form changes do not affect the merge.</param>
    public static CheckpointMerge Create(
        GameCheckpointDto opened, GameCheckpointDto recorded, CheckpointFormModel yours,
        string homeTeamName, string awayTeamName, Func<int, string> periodLabel)
    {
        ArgumentNullException.ThrowIfNull(opened);
        ArgumentNullException.ThrowIfNull(recorded);
        ArgumentNullException.ThrowIfNull(yours);

        // Snapshot the draft's values now.
        var period = yours.Period;
        var clock = yours.Clock?.Trim();
        var homeScore = yours.HomeScore;
        var awayScore = yours.AwayScore;
        var homeStats = yours.HomeStats.Clone();
        var awayStats = yours.AwayStats.Clone();

        (string, string) Moment(int p, int seconds) => ($"{p}|{seconds}", $"{periodLabel(p)} {DisplayFormatting.FormatClock(seconds)}");
        // A draft clock that does not parse can never equal a recorded one; validation
        // rejects it when the draft is saved.
        var yoursMoment = DisplayFormatting.TryParseClock(clock, out var yoursSeconds)
            ? Moment(period, yoursSeconds)
            : ($"{period}|{clock}", $"{periodLabel(period)} {clock}");
        static (string, string) Count(int? value) => (value?.ToString() ?? "", value?.ToString() ?? "-");

        var fields = new List<Field>
        {
            new("moment", "Moment",
                Moment(opened.Timing.CurrentPeriod, opened.Timing.ClockRemainingSeconds),
                Moment(recorded.Timing.CurrentPeriod, recorded.Timing.ClockRemainingSeconds),
                yoursMoment,
                d => { d.Period = period; d.Clock = clock; }),
            new("home-score", $"{homeTeamName} (Home) score", Count(opened.HomeScore), Count(recorded.HomeScore), Count(homeScore),
                d => d.HomeScore = homeScore),
            new("away-score", $"{awayTeamName} (Away) score", Count(opened.AwayScore), Count(recorded.AwayScore), Count(awayScore),
                d => d.AwayScore = awayScore)
        };

        foreach (var (side, pick, mine, target) in new (string, Func<GameCheckpointDto, CheckpointTeamStatsDto>, CheckpointTeamStatsDto, Func<CheckpointFormModel, CheckpointTeamStatsDto>)[]
        {
            ("Home", c => c.HomeStats, homeStats, d => d.HomeStats),
            ("Away", c => c.AwayStats, awayStats, d => d.AwayStats)
        })
        {
            foreach (var stat in CheckpointTeamStatsDto.Fields)
            {
                var value = stat.Get(mine);
                fields.Add(new Field(
                    $"{side.ToLowerInvariant()}-{stat.Label.ToLowerInvariant().Replace(' ', '-')}",
                    $"{side} {stat.Label}",
                    Count(stat.Get(pick(opened))), Count(stat.Get(pick(recorded))), Count(value),
                    d => stat.Set(target(d), value)));
            }
        }

        return new CheckpointMerge(opened, recorded, fields);
    }

    /// <summary>
    /// The complete merged checkpoint: the recorded version, with the coach's edits
    /// carried forward where they win. Requires every conflict to be resolved.
    /// </summary>
    public CheckpointFormModel BuildDraft()
    {
        if (!AllResolved)
            throw new InvalidOperationException("Choose a value for every conflicting field first.");

        var draft = CheckpointFormModel.FromCheckpoint(Recorded);
        foreach (var field in Fields.Where(f => f.Result == Side.Yours))
            field.ApplyYours(draft);
        return draft;
    }
}
