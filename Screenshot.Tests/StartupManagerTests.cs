using Windows.ApplicationModel;
using Xunit;

namespace Screenshot.Tests;

public sealed class StartupManagerTests
{
    private sealed class FakeStartupRegistry : IStartupRegistry
    {
        public Dictionary<string, string> RunValues { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, byte[]> ApprovedValues { get; } = new(StringComparer.OrdinalIgnoreCase);

        public string? GetRunValue(string valueName) =>
            RunValues.TryGetValue(valueName, out var v) ? v : null;

        public void SetRunValue(string valueName, string command) =>
            RunValues[valueName] = command;

        public void DeleteRunValue(string valueName) =>
            RunValues.Remove(valueName);

        public byte[]? GetApprovedBytes(string valueName) =>
            ApprovedValues.TryGetValue(valueName, out var b) ? b : null;

        public void DeleteApprovedValue(string valueName) =>
            ApprovedValues.Remove(valueName);
    }

    [Theory]
    [InlineData(new[] { "--startup" }, true)]
    [InlineData(new[] { "--STARTUP" }, true)]
    [InlineData(new[] { "--other", "--startup" }, true)]
    [InlineData(new[] { "--other" }, false)]
    [InlineData(new string[0], false)]
    public void HasStartupArg_MatchesStartupFlagCaseInsensitively(string[] args, bool expected)
    {
        Assert.Equal(expected, StartupManager.HasStartupArg(args));
    }

    [Fact]
    public void HasStartupArg_ReturnsFalseForNull()
    {
        Assert.False(StartupManager.HasStartupArg(null));
    }

    [Fact]
    public void FormatRunCommand_QuotesExecutablePathAndAppendsFlag()
    {
        string cmd = StartupManager.FormatRunCommand(@"C:\Program Files\Capture Everything\CaptureEverything.exe");
        Assert.Equal("\"C:\\Program Files\\Capture Everything\\CaptureEverything.exe\" --startup", cmd);
    }

    [Fact]
    public void MapStartupTaskState_MapsAllWinRtStates()
    {
        Assert.Equal(StartupStatus.Disabled, StartupManager.MapStartupTaskState(StartupTaskState.Disabled));
        Assert.Equal(StartupStatus.Enabled, StartupManager.MapStartupTaskState(StartupTaskState.Enabled));
        Assert.Equal(StartupStatus.Enabled, StartupManager.MapStartupTaskState(StartupTaskState.EnabledByPolicy));
        Assert.Equal(StartupStatus.DisabledByUser, StartupManager.MapStartupTaskState(StartupTaskState.DisabledByUser));
        Assert.Equal(StartupStatus.DisabledByPolicy, StartupManager.MapStartupTaskState(StartupTaskState.DisabledByPolicy));
    }

    [Fact]
    public void RegistryStartup_EnableDisableAndStartupApprovedRoundTrip()
    {
        var store = new FakeStartupRegistry();
        const string fakeExe = @"C:\Apps\CaptureEverything\CaptureEverything.exe";

        // Initially disabled
        Assert.Equal(StartupStatus.Disabled, StartupManager.GetRegistryStatus(store));

        // Enable writes quoted command with --startup
        var enabled = StartupManager.SetRegistryEnabled(store, true, fakeExe);
        Assert.Equal(StartupStatus.Enabled, enabled);
        Assert.Equal(StartupStatus.Enabled, StartupManager.GetRegistryStatus(store));
        Assert.Equal(StartupManager.FormatRunCommand(fakeExe), store.GetRunValue("CaptureEverything"));

        // Simulate user disabling the entry in Windows Task Manager / Startup Apps (byte 0 = 0x03)
        store.ApprovedValues["CaptureEverything"] = [0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal(StartupStatus.DisabledByUser, StartupManager.GetRegistryStatus(store));

        // Re-enabling clears the disabled StartupApproved override and restores Enabled
        var reEnabled = StartupManager.SetRegistryEnabled(store, true, fakeExe);
        Assert.Equal(StartupStatus.Enabled, reEnabled);
        Assert.Null(store.GetApprovedBytes("CaptureEverything"));

        // Disabling removes the Run value
        var disabled = StartupManager.SetRegistryEnabled(store, false, fakeExe);
        Assert.Equal(StartupStatus.Disabled, disabled);
        Assert.Equal(StartupStatus.Disabled, StartupManager.GetRegistryStatus(store));
        Assert.Null(store.GetRunValue("CaptureEverything"));
    }

    [Fact]
    public void RegistryStartup_EnableWithMissingExePath_ReturnsUnavailable()
    {
        var store = new FakeStartupRegistry();
        Assert.Equal(StartupStatus.Unavailable, StartupManager.SetRegistryEnabled(store, true, null));
        Assert.Equal(StartupStatus.Unavailable, StartupManager.SetRegistryEnabled(store, true, "   "));
    }
}
