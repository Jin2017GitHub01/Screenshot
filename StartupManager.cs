using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;

namespace Screenshot;

internal enum StartupStatus
{
    Disabled,
    Enabled,
    DisabledByUser,
    DisabledByPolicy,
    Unavailable
}

internal interface IStartupRegistry
{
    string? GetRunValue(string valueName);
    void SetRunValue(string valueName, string command);
    void DeleteRunValue(string valueName);
    byte[]? GetApprovedBytes(string valueName);
    void DeleteApprovedValue(string valueName);
}

internal sealed class WindowsStartupRegistry : IStartupRegistry
{
    private const string RunRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupApprovedSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static WindowsStartupRegistry Instance { get; } = new();

    public string? GetRunValue(string valueName)
    {
        using var runKey = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, writable: false);
        return runKey?.GetValue(valueName) as string;
    }

    public void SetRunValue(string valueName, string command)
    {
        using var runKey = Registry.CurrentUser.CreateSubKey(RunRegistrySubKey, writable: true);
        runKey?.SetValue(valueName, command, RegistryValueKind.String);
    }

    public void DeleteRunValue(string valueName)
    {
        using var runKey = Registry.CurrentUser.OpenSubKey(RunRegistrySubKey, writable: true);
        runKey?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public byte[]? GetApprovedBytes(string valueName)
    {
        using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedSubKey, writable: false);
        return approvedKey?.GetValue(valueName) as byte[];
    }

    public void DeleteApprovedValue(string valueName)
    {
        using var approvedKey = Registry.CurrentUser.OpenSubKey(StartupApprovedSubKey, writable: true);
        approvedKey?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}

/// <summary>
/// Manages "Start with Windows" for both MSIX (Microsoft Store) packages via
/// <see cref="StartupTask"/> and unpackaged desktop builds via HKCU\...\Run.
/// </summary>
internal static class StartupManager
{
    public const string StartupTaskId = "CaptureEverythingStartup";
    public const string StartupArg = "--startup";

    private const string RegistryValueName = "CaptureEverything";

    private const int ErrorSuccess = 0;
    private const int ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);

    public static bool IsPackaged { get; } = DetectPackaged();

    private static bool DetectPackaged()
    {
        try
        {
            uint length = 0;
            int rc = GetCurrentPackageFullName(ref length, IntPtr.Zero);
            return rc is ErrorSuccess or ErrorInsufficientBuffer;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Returns true if the process was launched automatically at Windows sign-in
    /// (via MSIX StartupTask activation or the unpackaged <c>--startup</c> flag).
    /// </summary>
    public static bool IsLaunchedAtStartup(string[]? args)
    {
        if (HasStartupArg(args))
            return true;

        if (IsPackaged)
        {
            try
            {
                var activated = AppInstance.GetActivatedEventArgs();
                if (activated?.Kind == ActivationKind.StartupTask)
                    return true;
            }
            catch
            {
                // Ignore WinRT activation lookup failures and fall back to normal launch.
            }
        }

        return false;
    }

    internal static bool HasStartupArg(string[]? args)
    {
        if (args is null || args.Length == 0)
            return false;

        foreach (string arg in args)
        {
            if (string.Equals(arg, StartupArg, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal static string FormatRunCommand(string exePath) => $"\"{exePath}\" {StartupArg}";

    public static async Task<StartupStatus> GetStatusAsync()
    {
        if (IsPackaged)
        {
            try
            {
                var task = await StartupTask.GetAsync(StartupTaskId);
                return MapStartupTaskState(task.State);
            }
            catch
            {
                return StartupStatus.Unavailable;
            }
        }

        return GetRegistryStatus(WindowsStartupRegistry.Instance, RegistryValueName);
    }

    public static async Task<StartupStatus> SetEnabledAsync(bool enable)
    {
        if (IsPackaged)
        {
            try
            {
                var task = await StartupTask.GetAsync(StartupTaskId);
                if (enable)
                {
                    var state = await task.RequestEnableAsync();
                    return MapStartupTaskState(state);
                }
                else
                {
                    task.Disable();
                    return MapStartupTaskState(task.State);
                }
            }
            catch
            {
                return StartupStatus.Unavailable;
            }
        }

        return SetRegistryEnabled(
            WindowsStartupRegistry.Instance,
            enable,
            Environment.ProcessPath,
            RegistryValueName);
    }

    internal static StartupStatus GetRegistryStatus(IStartupRegistry store, string valueName = RegistryValueName)
    {
        try
        {
            var raw = store.GetRunValue(valueName);
            if (string.IsNullOrWhiteSpace(raw))
                return StartupStatus.Disabled;

            var bytes = store.GetApprovedBytes(valueName);
            if (bytes is { Length: >= 1 } && (bytes[0] & 1) == 1)
                return StartupStatus.DisabledByUser;

            return StartupStatus.Enabled;
        }
        catch
        {
            return StartupStatus.Unavailable;
        }
    }

    internal static StartupStatus SetRegistryEnabled(
        IStartupRegistry store,
        bool enable,
        string? exePath,
        string valueName = RegistryValueName)
    {
        try
        {
            if (enable)
            {
                if (string.IsNullOrWhiteSpace(exePath))
                    return StartupStatus.Unavailable;

                store.SetRunValue(valueName, FormatRunCommand(exePath));

                try
                {
                    var bytes = store.GetApprovedBytes(valueName);
                    if (bytes is { Length: >= 1 } && (bytes[0] & 1) == 1)
                        store.DeleteApprovedValue(valueName);
                }
                catch
                {
                    // Best effort: if StartupApproved cannot be updated, status will report DisabledByUser.
                }
            }
            else
            {
                store.DeleteRunValue(valueName);
            }

            return GetRegistryStatus(store, valueName);
        }
        catch
        {
            return StartupStatus.Unavailable;
        }
    }

    public static void OpenWindowsStartupSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
        }
        catch
        {
            // Ignore if the Settings URI cannot be launched.
        }
    }

    internal static StartupStatus MapStartupTaskState(StartupTaskState state) => state switch
    {
        StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy => StartupStatus.Enabled,
        StartupTaskState.Disabled => StartupStatus.Disabled,
        StartupTaskState.DisabledByUser => StartupStatus.DisabledByUser,
        StartupTaskState.DisabledByPolicy => StartupStatus.DisabledByPolicy,
        _ => StartupStatus.Unavailable
    };
}
