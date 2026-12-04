using CoachHoopsAI.Domain.CompetitionFeeds;

namespace CoachHoopsAI.Domain.Tests.CompetitionFeeds;

public class CompetitionFeedRulesTests
{
    [Theory]
    [InlineData("sample-feed", true)]
    [InlineData("feed2", true)]
    [InlineData("-feed", false)]
    [InlineData("Sample-Feed", false)]
    [InlineData("sample_feed", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ProviderIds_AreLowerCaseLettersDigitsAndHyphens(string? value, bool valid) =>
        Assert.Equal(valid, CompetitionFeedRules.IsValidProviderId(value));

    [Fact]
    public void ProviderIds_HaveAMaximumLength()
    {
        Assert.True(CompetitionFeedRules.IsValidProviderId(new string('a', CompetitionFeedRules.ProviderIdMaxLength)));
        Assert.False(CompetitionFeedRules.IsValidProviderId(new string('a', CompetitionFeedRules.ProviderIdMaxLength + 1)));
    }

    [Theory]
    [InlineData("NL-123", true)]
    [InlineData("urn:comp:42", true)]
    [InlineData("a.b_c", true)]
    [InlineData(".hidden", false)]
    [InlineData("https://x.example", false)]
    [InlineData("a/b", false)]
    [InlineData("a b", false)]
    [InlineData("a?b", false)]
    [InlineData("a#b", false)]
    [InlineData("a%2Fb", false)]
    [InlineData("a@b", false)]
    [InlineData("a\b", false)]
    public void ExternalCompetitionIds_AreIdentifiers_NeverUrlsOrPaths(string value, bool valid) =>
        Assert.Equal(valid, CompetitionFeedRules.IsValidExternalCompetitionId(value));

    [Theory]
    [InlineData("18447001", true)]
    [InlineData("urn:game:1", true)]
    [InlineData("1/2", false)]
    [InlineData("x?y=1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void FixtureIds_FollowTheIdentifierRule(string? value, bool valid) =>
        Assert.Equal(valid, CompetitionFeedRules.IsValidFixtureId(value));

    [Fact]
    public void Normalized_TrimsEveryValue_AndTurnsABlankSeasonIntoNone()
    {
        var details = new CompetitionFeedMappingDetails
        {
            CompetitionName = " National League ",
            Country = " Greece",
            Season = "   ",
            ProviderId = "sample-feed ",
            ExternalCompetitionId = " NL-123"
        }.Normalized();

        Assert.Equal(new CompetitionFeedMappingDetails
        {
            CompetitionName = "National League",
            Country = "Greece",
            Season = null,
            ProviderId = "sample-feed",
            ExternalCompetitionId = "NL-123"
        }, details);
    }
}
