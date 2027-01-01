using ChargeKeeper.Services;
using Xunit;

namespace ChargeKeeper.Tests;

/// <summary>A readiness that says yes while the computer cannot be woken misleads an automation.</summary>
public class WakeReadinessTests
{
    [Theory]
    [InlineData("Dock Ethernet", true, true)]
    [InlineData("Dock Ethernet", false, false)]
    [InlineData("Some Wi-Fi", true, false)]
    public void ReadyNeedsAnArmedWiredAdapterOnMains(string armed, bool onMains, bool ready) =>
        Assert.Equal(ready, WakeReadiness.Decide([armed], ["Dock Ethernet"], onMains));

    [Fact]
    public void AnUnreadListSaysNothing() => Assert.Null(WakeReadiness.Decide(null, ["Dock Ethernet"], true));
}
