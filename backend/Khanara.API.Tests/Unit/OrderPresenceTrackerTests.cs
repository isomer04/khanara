using Khanara.API.SignalR;

namespace Khanara.API.Tests.Unit;

public class OrderPresenceTrackerTests
{
    private readonly OrderPresenceTracker _tracker = new();

    [Fact]
    public void ClosingOneOfTwoTabs_KeepsUserOnline()
    {
        _tracker.UserJoined(901, "u1", "tab-1");
        _tracker.UserJoined(901, "u1", "tab-2");

        _tracker.RemoveConnection("tab-1");
        _tracker.IsViewing(901, "u1").Should().BeTrue();

        _tracker.UserLeft(901, "u1", "tab-2");
        _tracker.IsViewing(901, "u1").Should().BeFalse();
    }

    [Fact]
    public void LeavingWithoutJoining_DoesNotRemoveAnotherTab()
    {
        _tracker.UserJoined(902, "u1", "tab-1");
        _tracker.UserLeft(902, "u1", "tab-never-joined");
        _tracker.IsViewing(902, "u1").Should().BeTrue();
    }
}
