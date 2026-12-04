using System.Text;

namespace CoachHoopsAI.Domain.GameSummaries
{
    // The rendered text of a game summary: sections of keyed lines, and (for the box
    // score) a table. Produced by GameSummaryWriter from the evidence alone, and saved
    // with the summary exactly as written, so a reopened summary reads as it was saved.
    // Keys are stable identifiers of what a line says (clients may pick lines by key);
    // the text is presentation and may be reworded by a later writer version.
    public sealed record GameSummaryDocument
    {
        public required IReadOnlyList<GameSummarySection> Sections { get; init; }

        public GameSummarySection? Section(string key) => Sections.FirstOrDefault(s => s.Key == key);

        // Value equality of the whole document (records compare lists by reference).
        public bool SameAs(GameSummaryDocument other)
        {
            ArgumentNullException.ThrowIfNull(other);
            return Canonical() == other.Canonical();
        }

        private string Canonical()
        {
            var text = new StringBuilder();
            void Add(string? value) => text.Append(value?.Length ?? -1).Append(':').Append(value).Append('|');
            foreach (var section in Sections)
            {
                Add("section"); Add(section.Key); Add(section.Title);
                foreach (var line in section.Lines) { Add(line.Key); Add(line.Text); }
                if (section.Table is { } table)
                {
                    Add("table"); Add(table.HomeHeading); Add(table.AwayHeading);
                    foreach (var row in table.Rows) { Add(row.Key); Add(row.Label); Add(row.Home); Add(row.Away); }
                }
            }
            return text.ToString();
        }
    }

    public sealed record GameSummarySection
    {
        public required string Key { get; init; }
        public required string Title { get; init; }
        public IReadOnlyList<GameSummaryLine> Lines { get; init; } = [];
        public GameSummaryTable? Table { get; init; }
    }

    public sealed record GameSummaryLine(string Key, string Text);

    public sealed record GameSummaryTable
    {
        public required string HomeHeading { get; init; }
        public required string AwayHeading { get; init; }
        public required IReadOnlyList<GameSummaryTableRow> Rows { get; init; }
    }

    public sealed record GameSummaryTableRow(string Key, string Label, string Home, string Away);
}
