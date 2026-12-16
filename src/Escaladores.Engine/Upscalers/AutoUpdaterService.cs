using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace PanelDeControl.Hardware.Upscalers;

public sealed record AppUpdateInfo(
    Version LatestVersion,
    string TagName,
    string DownloadUrl,
    string AssetName,
    string ReleaseUrl);

/// <summary>
/// Checks GitHub Releases for newer versions of Game Enhancer for Windows (with rate-limit-free redirect fallback),
/// downloads the portable ZIP, and applies a retry-safe in-place self-update (safe inside OneDrive folders).
/// </summary>
public sealed class AutoUpdaterService
{
    public const string RepoOwner = "Mrpapita2124";
    public const string RepoName = "game-enchancer-for.windows";
    private static readonly Uri LatestReleaseApi = new($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest");
    private static readonly Uri LatestReleaseWeb = new($"https://github.com/{RepoOwner}/{RepoName}/releases/latest");

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GameEnhancerForWindows", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    private static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Escaladores",
        "update.log");

    private static void Log(string msg)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"[{DateTimeOffset.Now:O}] {msg}{Environment.NewLine}");
        }
        catch { }
    }

    public async Task<AppUpdateInfo?> CheckForUpdateAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        var normalizedCurrent = new Version(currentVersion.Major, currentVersion.Minor, Math.Max(0, currentVersion.Build));
        Log($"CheckForUpdate current={normalizedCurrent}");

        var fromApi = await TryCheckViaApiAsync(normalizedCurrent, cancellationToken).ConfigureAwait(false);
        if (fromApi is not null)
        {
            Log($"Update found via API: {fromApi.TagName}");
            return fromApi;
        }

        // Fallback via web redirect (immune to GitHub API 60 req/hr unauthenticated rate limits)
        var fromRedirect = await TryCheckViaRedirectAsync(normalizedCurrent, cancellationToken).ConfigureAwait(false);
        if (fromRedirect is not null)
        {
            Log($"Update found via redirect: {fromRedirect.TagName}");
        }
        return fromRedirect;
    }

    private static async Task<AppUpdateInfo?> TryCheckViaApiAsync(Version normalizedCurrent, CancellationToken cancellationToken)
    {
        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApi, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                Log($"API status={(int)resp.StatusCode}");
                return null;
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (!TryParseNewerVersion(tag, normalizedCurrent, out var latest)) return null;

            string? downloadUrl = null;
            string? assetName = null;
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                    var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url)
                        && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                        && name.Contains("win-x64", StringComparison.OrdinalIgnoreCase))
                    {
                        assetName = name;
                        downloadUrl = url;
                        break;
                    }
                }
            }

            if (string.IsNullOrEmpty(downloadUrl) || string.IsNullOrEmpty(assetName)) return null;
            var releaseUrl = root.TryGetProperty("html_url", out var html) ? html.GetString() ?? "" : "";
            return new AppUpdateInfo(latest, tag!, downloadUrl, assetName, releaseUrl);
        }
        catch (Exception ex)
        {
            Log($"API exception: {ex.Message}");
            return null;
        }
    }

    private static async Task<AppUpdateInfo?> TryCheckViaRedirectAsync(Version normalizedCurrent, CancellationToken cancellationToken)
    {
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GameEnhancerForWindows", "1.0"));
            using var resp = await client.GetAsync(LatestReleaseWeb, cancellationToken).ConfigureAwait(false);
            var loc = resp.Headers.Location?.ToString();
            if (string.IsNullOrEmpty(loc)) return null;

            var idx = loc.LastIndexOf("/tag/", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            var tag = loc.Substring(idx + 5).Trim('/');
            if (!TryParseNewerVersion(tag, normalizedCurrent, out var latest)) return null;

            var assetName = $"Game-Enhancer-for-Windows-{tag}-portable-win-x64.zip";
            var downloadUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{tag}/{assetName}";
            return new AppUpdateInfo(latest, tag, downloadUrl, assetName, loc);
        }
        catch (Exception ex)
        {
            Log($"Redirect exception: {ex.Message}");
            return null;
        }
    }

    private static bool TryParseNewerVersion(string? tag, Version normalizedCurrent, out Version latest)
    {
        latest = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var clean = tag.TrimStart('v', 'V').Split('-')[0];
        if (!Version.TryParse(clean, out var parsed)) return false;
        latest = new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build));
        return latest > normalizedCurrent;
    }

    public async Task<bool> DownloadAndApplyUpdateAsync(AppUpdateInfo update, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var currentExe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(currentExe) || !File.Exists(currentExe)) return false;

        var appDir = Path.GetDirectoryName(currentExe)!;
        var tempRoot = Path.Combine(Path.GetTempPath(), "EscaladoresUpdate-" + Guid.NewGuid().ToString("N"));
        var zipPath = Path.Combine(tempRoot, update.AssetName);
        var extractDir = Path.Combine(tempRoot, "extracted");
        Directory.CreateDirectory(tempRoot);
        Directory.CreateDirectory(extractDir);

        Log($"Downloading {update.DownloadUrl} -> {zipPath}");
        progress?.Report($"Descargando actualización {update.TagName}...");
        using (var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
        {
            dlClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GameEnhancerForWindows", "1.0"));
            using var resp = await dlClient.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;

            await using var src = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var dst = File.Create(zipPath);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                done += read;
                if (total > 0)
                {
                    var pct = (int)Math.Min(100, (done * 100) / total);
                    progress?.Report($"Descargando {update.TagName}... {pct}% ({done / 1048576.0:0.0} / {total / 1048576.0:0.0} MB)");
                }
            }
        }

        progress?.Report($"Extrayendo {update.TagName}...");
        ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

        var newExe = Directory.EnumerateFiles(extractDir, "Escaladores.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (string.IsNullOrEmpty(newExe))
        {
            Log("Extracted archive did not contain Escaladores.exe");
            return false;
        }
        var payloadDir = Path.GetDirectoryName(newExe)!;

        // Retry-safe batch script: handles OneDrive / antivirus file locks after process exit.
        var pid = Environment.ProcessId;
        var scriptPath = Path.Combine(tempRoot, "apply_update.cmd");
        var script = $@"@echo off
setlocal enabledelayedexpansion
echo [%date% %time%] Waiting for PID {pid} >> ""{LogPath}""
set /a waitCount=0
:waitloop
tasklist /FI ""PID eq {pid}"" 2>NUL | find ""{pid}"" >NUL
if not errorlevel 1 (
    set /a waitCount+=1
    if !waitCount! LSS 30 (
        timeout /t 1 /nobreak >NUL
        goto waitloop
    )
)
timeout /t 1 /nobreak >NUL
set /a tries=0
:copyloop
set /a tries+=1
robocopy ""{payloadDir}"" ""{appDir}"" /E /IS /IT /R:5 /W:1 /NFL /NDL /NJH /NJS >NUL
if errorlevel 8 (
    echo [%date% %time%] Robocopy attempt !tries! failed with code !errorlevel! >> ""{LogPath}""
    if !tries! LSS 12 (
        timeout /t 1 /nobreak >NUL
        goto copyloop
    )
) else (
    echo [%date% %time%] Update {update.TagName} copied successfully on attempt !tries! >> ""{LogPath}""
)
start """" ""{currentExe}""
rmdir /S /Q ""{tempRoot}"" >NUL 2>&1
";
        File.WriteAllText(scriptPath, script);
        Log($"Launching updater script: {scriptPath}");

        progress?.Report($"Aplicando {update.TagName} y reiniciando...");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/C \"\"{scriptPath}\"\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        });

        return true;
    }
}
