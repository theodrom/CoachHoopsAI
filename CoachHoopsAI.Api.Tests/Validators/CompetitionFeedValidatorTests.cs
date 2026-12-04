using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;

namespace CoachHoopsAI.Api.Tests.Validators;

public class CompetitionFeedValidatorTests
{
    private readonly CompetitionFeedMappingRequestValidator _validator = new();

    private static CompetitionFeedMappingRequest Valid() => new()
    {
        CompetitionName = "National League",
        Country = "Greece",
        Season = "2026-27",
        ProviderId = "sample-feed",
        ExternalCompetitionId = "NL-123"
    };

    [Fact]
    public void AValidRequest_Passes_WithOrWithoutASeason()
    {
        Assert.True(_validator.Validate(Valid()).IsValid);
        var noSeason = Valid();
        noSeason.Season = null;
        Assert.True(_validator.Validate(noSeason).IsValid);
    }

    [Theory]
    [InlineData("https://evil.example/feed")]
    [InlineData("//evil.example")]
    [InlineData("NL 123")]
    [InlineData("NL/123")]
    [InlineData("NL?x=1")]
    [InlineData("NL#1")]
    [InlineData("user@host")]
    [InlineData("%2F")]
    [InlineData("")]
    [InlineData(null)]
    public void ExternalCompetitionId_ThatCouldActAsAUrlOrPath_IsRejected(string? value)
    {
        var request = Valid();
        request.ExternalCompetitionId = value;

        var result = _validator.Validate(request);

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(CompetitionFeedMappingRequest.ExternalCompetitionId));
    }

    [Theory]
    [InlineData("NL-123")]
    [InlineData("comp_42.2026")]
    [InlineData("urn:comp:42")]
    public void ExternalCompetitionId_PlainIdentifiers_AreAccepted(string value)
    {
        var request = Valid();
        request.ExternalCompetitionId = value;
        Assert.True(_validator.Validate(request).IsValid);
    }

    [Theory]
    [InlineData("Sample-Feed")]
    [InlineData("https://x")]
    [InlineData("")]
    [InlineData(null)]
    public void ProviderId_MustLookLikeAConfiguredId(string? value)
    {
        var request = Valid();
        request.ProviderId = value;
        Assert.Contains(_validator.Validate(request).Errors, e => e.PropertyName == nameof(CompetitionFeedMappingRequest.ProviderId));
    }

    [Fact]
    public void RequiredAndLengthLimits_AreEnforced()
    {
        var request = Valid();
        request.CompetitionName = " ";
        request.Country = new string('x', 81);
        request.Season = new string('x', 21);
        request.ExpectedVersion = 0;

        var fields = _validator.Validate(request).Errors.Select(e => e.PropertyName).ToHashSet();

        Assert.Contains("CompetitionName", fields);
        Assert.Contains("Country", fields);
        Assert.Contains("Season", fields);
        Assert.Contains("ExpectedVersion", fields);
    }

    [Fact]
    public void EnabledRequest_NeedsBothValues()
    {
        var validator = new CompetitionFeedEnabledRequestValidator();

        Assert.True(validator.Validate(new CompetitionFeedEnabledRequest { Enabled = false, ExpectedVersion = 1 }).IsValid);
        var fields = validator.Validate(new CompetitionFeedEnabledRequest()).Errors.Select(e => e.PropertyName).ToHashSet();
        Assert.Contains("Enabled", fields);
        Assert.Contains("ExpectedVersion", fields);
    }
}
