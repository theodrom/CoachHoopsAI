using CoachHoopsAI.Api.Contracts;
using CoachHoopsAI.Api.Validators;

namespace CoachHoopsAI.Api.Tests.Validators;

public class StaffReviewValidatorTests
{
    private readonly GameObservationRequestValidator _observation = new();
    private readonly CheckpointVerificationRequestValidator _verification = new();

    [Theory]
    [InlineData(1, true)]
    [InlineData(7, true)]
    [InlineData(0, false)]
    [InlineData(null, false)]
    public void Verification_RevisionMustBePositive(int? revision, bool valid) =>
        Assert.Equal(valid, _verification.Validate(new CheckpointVerificationRequest { Revision = revision }).IsValid);

    [Fact]
    public void Observation_Valid() =>
        Assert.True(_observation.Validate(new GameObservationRequest { OperationId = Guid.NewGuid(), AuthorName = "Maria", Text = "We rushed shots in Q4." }).IsValid);

    [Fact]
    public void Observation_OperationIdRequired_AndNotEmpty()
    {
        var missing = _observation.Validate(new GameObservationRequest { AuthorName = "Maria", Text = "x" });
        var empty = _observation.Validate(new GameObservationRequest { OperationId = Guid.Empty, AuthorName = "Maria", Text = "x" });

        Assert.Contains(missing.Errors, e => e.PropertyName == "OperationId");
        Assert.Contains(empty.Errors, e => e.PropertyName == "OperationId");
    }

    [Theory]
    [InlineData(null, "text")]
    [InlineData("   ", "text")]
    [InlineData("Maria", null)]
    [InlineData("Maria", " \n ")]
    public void Observation_AuthorAndTextRequired(string? author, string? text) =>
        Assert.False(_observation.Validate(new GameObservationRequest { OperationId = Guid.NewGuid(), AuthorName = author, Text = text }).IsValid);

    [Fact]
    public void Observation_LengthLimits_ApplyToTrimmedValues()
    {
        var atLimit = new GameObservationRequest
        {
            OperationId = Guid.NewGuid(),
            AuthorName = "  " + new string('a', GameObservationRequestValidator.AuthorNameMaxLength) + "  ",
            Text = new string('t', GameObservationRequestValidator.TextMaxLength)
        };
        Assert.True(_observation.Validate(atLimit).IsValid);

        var tooLong = new GameObservationRequest
        {
            AuthorName = new string('a', GameObservationRequestValidator.AuthorNameMaxLength + 1),
            Text = new string('t', GameObservationRequestValidator.TextMaxLength + 1)
        };
        var result = _observation.Validate(tooLong);
        Assert.Contains(result.Errors, e => e.PropertyName == "AuthorName");
        Assert.Contains(result.Errors, e => e.PropertyName == "Text");
    }
}
