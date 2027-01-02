using ChargeKeeper.Services;
using Xunit;

namespace ChargeKeeper.Tests;

/// <summary>When a restart press is too close to a resume to be acted on.</summary>
public class RestartCommandGateTests
{
    private const long ReceivedAt = 100_000;

    [Fact]
    public void WithNoResumeYet_APressIsNotStale() =>
        Assert.False(RestartCommandGate.IsStale(ReceivedAt, null));

    [Theory]
    [InlineData(-10_000, true)]
    [InlineData(2_000, true)]
    [InlineData(-31_000, false)]
    public void APressIsStale_WhenTheResumeIsCloseToItOrAfterIt(long resumeOffset, bool stale) =>
        Assert.Equal(stale, RestartCommandGate.IsStale(ReceivedAt, ReceivedAt + resumeOffset));
}
