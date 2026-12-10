using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PvAutopilot.Sources.Zerez;

namespace PvAutopilot.Tests.Sources.Zerez;

public class PlaywrightUnitRegisterTests
{
    private static PlaywrightUnitRegister Register(bool recorded) =>
        new(Options.Create(new ZerezOptions()), NullLogger<PlaywrightUnitRegister>.Instance) { Recorded = recorded };

    [Fact]
    public async Task Without_recorded_selectors_the_reader_is_inactive_and_finds_nothing_without_a_browser()
    {
        var register = Register(recorded: false);

        Assert.False(register.IsActive);
        Assert.Null(await register.FindAsync("E-1", default)); // würde sonst Playwright starten
    }

    [Fact]
    public void Reader_is_active_once_selectors_are_recorded()
    {
        Assert.True(Register(recorded: true).IsActive);
    }

    [Fact]
    public void Default_follows_the_selector_recording_state()
    {
        var register = new PlaywrightUnitRegister(Options.Create(new ZerezOptions()), NullLogger<PlaywrightUnitRegister>.Instance);

        Assert.Equal(ZerezSelectors.IsRecorded, register.IsActive);
    }
}
