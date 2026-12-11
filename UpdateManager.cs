using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using Windows.ApplicationModel;
using Windows.Services.Store;
using WinRT.Interop;

namespace Screenshot;

internal enum UpdateState
{
    UpToDate,
    UpdateAvailable,
    StoreCheckRequired,
    Failed
}

internal enum UpdateApplyOutcome
{
    Completed,
    Canceled,
    OpenedStore,
    Failed
}

internal sealed record UpdateCheckResult(
    UpdateState State,
    Version CurrentVersion,
    Version? LatestVersion = null,
    string? ReleaseUrl = null,
    IReadOnlyList<StorePackageUpdate>? StoreUpdates = null,
    string? ErrorMessage = null);

/// <summary>
/// Checks for updates and installs them via Microsoft Store (<see cref="StoreContext"/>)
/// for packaged MSIX builds, or checks GitHub Releases / opens Microsoft Store for unpackaged builds.
/// </summary>
internal static class UpdateManager
{
    public const string StoreProductId = "9mwkjtnf40cr";
    public const string StoreAppUri = $"ms-windows-store://pdp/?productid={StoreProductId}";
    public const string StoreWebUrl = $"https://apps.microsoft.com/detail/{StoreProductId}";
    private const string GitHubLatestReleaseApi = "https://api.github.com/repos/Jin2017GitHub01/Screenshot/releases/latest";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CaptureEverything/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersion => GetCurrentVersion();
    public static UpdateCheckResult? LastCheckResult { get; private set; }

    public static Version GetCurrentVersion()
    {
        if (StartupManager.IsPackaged)
        {
            try
            {
                PackageVersion v = Package.Current.Id.Version;
                return new Version(v.Major, v.Minor, v.Build, v.Revision);
            }
            catch
            {
                // Fall back to assembly version if package identity lookup fails.
            }
        }

        return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);
    }

    public static string FormatVersion(Version version)
    {
        int major = Math.Max(0, version.Major);
        int minor = Math.Max(0, version.Minor);
        int build = Math.Max(0, version.Build);
        int revision = Math.Max(0, version.Revision);
        return revision > 0
            ? $"v{major}.{minor}.{build}.{revision}"
            : $"v{major}.{minor}.{build}";
    }

    internal static bool TryParseReleaseVersion(string? tag, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(tag)) return false;

        string cleaned = tag.Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        int plus = cleaned.IndexOf('+');
        if (plus >= 0) cleaned = cleaned[..plus];

        if (!Version.TryParse(cleaned, out var parsed)) return false;
        version = NormalizeVersion(parsed);
        return true;
    }

    internal static bool IsNewerVersion(Version latest, Version current) =>
        NormalizeVersion(latest) > NormalizeVersion(current);

    internal static Version NormalizeVersion(Version v) =>
        new(
            Math.Max(0, v.Major),
            Math.Max(0, v.Minor),
            Math.Max(0, v.Build),
            Math.Max(0, v.Revision));

    internal static UpdateCheckResult ParseGitHubReleaseJson(string json, Version currentVersion)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string? tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
        string? url = root.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() : null;

        if (!TryParseReleaseVersion(tag, out var latest) || latest is null)
            return new UpdateCheckResult(UpdateState.StoreCheckRequired, currentVersion);

        if (IsNewerVersion(latest, currentVersion))
            return new UpdateCheckResult(UpdateState.UpdateAvailable, currentVersion, latest, url ?? StoreWebUrl);

        return new UpdateCheckResult(UpdateState.UpToDate, currentVersion, latest, url);
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(IntPtr ownerHwnd, CancellationToken ct = default)
    {
        Version current = GetCurrentVersion();

        if (StartupManager.IsPackaged)
        {
            try
            {
                var context = StoreContext.GetDefault();
                if (ownerHwnd != IntPtr.Zero)
                    InitializeWithWindow.Initialize(context, ownerHwnd);

                var updates = await context.GetAppAndOptionalStorePackageUpdatesAsync().AsTask(ct);
                LastCheckResult = updates is { Count: > 0 }
                    ? new UpdateCheckResult(UpdateState.UpdateAvailable, current, StoreUpdates: updates)
                    : new UpdateCheckResult(UpdateState.UpToDate, current);
                return LastCheckResult;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult(UpdateState.Failed, current, ErrorMessage: ex.Message);
            }
        }

        // Unpackaged desktop run: check GitHub Releases first; if no GitHub release exists, guide to Microsoft Store.
        try
        {
            using var response = await Http.GetAsync(GitHubLatestReleaseApi, ct);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new UpdateCheckResult(UpdateState.StoreCheckRequired, current, ReleaseUrl: StoreWebUrl);

            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateState.Failed, current, ErrorMessage: $"HTTP {(int)response.StatusCode}");

            string body = await response.Content.ReadAsStringAsync(ct);
            LastCheckResult = ParseGitHubReleaseJson(body, current);
            return LastCheckResult;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(UpdateState.Failed, current, ErrorMessage: ex.Message);
        }
    }

    public static async Task<UpdateApplyOutcome> ApplyUpdateAsync(
        UpdateCheckResult checkResult,
        IntPtr ownerHwnd,
        IProgress<double>? progress = null)
    {
        if (StartupManager.IsPackaged && checkResult.StoreUpdates is { Count: > 0 })
        {
            try
            {
                var context = StoreContext.GetDefault();
                if (ownerHwnd != IntPtr.Zero)
                    InitializeWithWindow.Initialize(context, ownerHwnd);

                var op = context.RequestDownloadAndInstallStorePackageUpdatesAsync(checkResult.StoreUpdates);
                if (progress != null)
                {
                    op.Progress = (_, p) =>
                    {
                        double pct = Math.Clamp(p.PackageDownloadProgress * 100.0, 0, 100);
                        progress.Report(pct);
                    };
                }

                StorePackageUpdateResult result = await op;
                return result.OverallState switch
                {
                    StorePackageUpdateState.Completed => UpdateApplyOutcome.Completed,
                    StorePackageUpdateState.Canceled => UpdateApplyOutcome.Canceled,
                    _ => OpenStoreFallback()
                };
            }
            catch
            {
                return OpenStoreFallback();
            }
        }

        if (!string.IsNullOrWhiteSpace(checkResult.ReleaseUrl) &&
            !string.Equals(checkResult.ReleaseUrl, StoreWebUrl, StringComparison.OrdinalIgnoreCase))
        {
            return OpenUrl(checkResult.ReleaseUrl) ? UpdateApplyOutcome.OpenedStore : UpdateApplyOutcome.Failed;
        }

        return OpenStoreFallback();
    }

    public static bool OpenStorePage()
    {
        if (OpenUrl(StoreAppUri)) return true;
        return OpenUrl(StoreWebUrl);
    }

    private static UpdateApplyOutcome OpenStoreFallback() =>
        OpenStorePage() ? UpdateApplyOutcome.OpenedStore : UpdateApplyOutcome.Failed;

    private static bool OpenUrl(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
