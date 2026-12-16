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
/// Checks GitHub Releases for newer versions of Game Enhancer for Windows, downloads the portable ZIP,
/// and applies an in-place self-update via a helper batch script that restarts the app automatically.
/// </summary>
public sealed class AutoUpdaterService
{
    public const string RepoOwner = "Mrpapita2124";
    public const string RepoName = "game-enchancer-for.windows";
    private static readonly Uri LatestReleaseApi = new($"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest");

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GameEnhancerForWindows", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public async Task<AppUpdateInfo?> CheckForUpdateAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApi, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag)) return null;

            var cleanTag = tag.TrimStart('v', 'V').Split('-')[0];
            if (!Version.TryParse(cleanTag, out var latest)) return null;

            var normalizedCurrent = new Version(currentVersion.Major, currentVersion.Minor, Math.Max(0, currentVersion.Build));
            var normalizedLatest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
            if (normalizedLatest <= normalizedCurrent) return null;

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
            return new AppUpdateInfo(normalizedLatest, tag, downloadUrl, assetName, releaseUrl);
        }
        catch
        {
            return null;
        }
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

        // Locate Escaladores.exe inside extracted archive (either root or nested one folder)
        var newExe = Directory.EnumerateFiles(extractDir, "Escaladores.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (string.IsNullOrEmpty(newExe)) return false;
        var payloadDir = Path.GetDirectoryName(newExe)!;

        // Write self-update batch script that waits for current PID to exit, copies new files, and relaunches
        var pid = Environment.ProcessId;
        var scriptPath = Path.Combine(tempRoot, "apply_update.cmd");
        var script = $@"@echo off
setlocal
:waitloop
tasklist /FI ""PID eq {pid}"" 2>NUL | find ""{pid}"" >NUL
if not errorlevel 1 (
    timeout /t 1 /nobreak >NUL
    goto waitloop
)
xcopy /E /Y /I ""{payloadDir}\*"" ""{appDir}\"" >NUL
start """" ""{currentExe}""
rmdir /S /Q ""{tempRoot}"" >NUL 2>&1
";
        File.WriteAllText(scriptPath, script);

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
