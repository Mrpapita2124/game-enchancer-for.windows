using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using PanelDeControl.Core.Upscalers;

namespace PanelDeControl.Hardware.Upscalers;

/// <summary>
/// Downloads and caches Intel's official XeSS 3 SDK DLLs (libxess_fg.dll + libxell.dll) from GitHub
/// so OptiScaler can run real Multi-Frame Generation (XeFG x2/x3/x4) on AMD, Intel, and NVIDIA GPUs.
/// </summary>
public sealed class XeFgRuntimeService
{
    public const string XeSsSdkVersion = "3.0.2";
    private const string XeSsSdkUrl = "https://github.com/intel/xess/releases/download/v3.0.2/XeSS_SDK_3.0.2.zip";

    private static readonly string[] RequiredDlls = { "libxess_fg.dll", "libxell.dll" };

    private static string CacheDir => Path.Combine(UpscalerPaths.CacheRoot, "xefg", XeSsSdkVersion);

    public bool IsCached() => RequiredDlls.All(dll => File.Exists(Path.Combine(CacheDir, dll)));

    public bool IsInstalledIn(string targetDir) =>
        !string.IsNullOrEmpty(targetDir) && RequiredDlls.All(dll => File.Exists(Path.Combine(targetDir, dll)));

    public async Task EnsureInstalledInAsync(string targetDir, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir))
        {
            throw new InvalidOperationException("No se encontró la carpeta de destino de OptiScaler.");
        }

        if (!IsCached())
        {
            await DownloadAndCacheAsync(progress, cancellationToken).ConfigureAwait(false);
        }

        progress?.Report("Instalando libxess_fg.dll y libxell.dll junto a OptiScaler...");
        foreach (var dll in RequiredDlls)
        {
            var src = Path.Combine(CacheDir, dll);
            var dst = Path.Combine(targetDir, dll);
            File.Copy(src, dst, overwrite: true);
        }
    }

    public void ApplyXeFgIni(string targetDir, bool fromGameMenu, string gameFgInput, string interpCount)
    {
        var iniPath = Path.Combine(targetDir, "OptiScaler.ini");
        if (!File.Exists(iniPath))
        {
            throw new FileNotFoundException("No se encontró OptiScaler.ini en la carpeta del juego.");
        }

        var countVal = interpCount is "1" or "2" or "3" ? interpCount : "1";
        var overrides = new List<KeyValuePair<string, string>>
        {
            new("FrameGen.Enabled", fromGameMenu ? "auto" : "true"),
            new("FrameGen.FGInput", fromGameMenu ? gameFgInput : "upscaler"),
            new("FrameGen.FGOutput", "xefg"),
            new("OptiFG.HUDFix", fromGameMenu ? "auto" : "true"),
            new("XeFG.InterpolationCount", countVal),
            new("XeFG.OverrideInterpolationCount", countVal),
        };

        var before = File.ReadAllText(iniPath);
        var updated = IniText.Apply(before, overrides);
        var tmp = iniPath + ".tmp";
        File.WriteAllText(tmp, updated);
        File.Move(tmp, iniPath, overwrite: true);
    }

    public (bool Active, bool FromGame, string InterpCount) ReadXeFgIniState(string targetDir)
    {
        var iniPath = Path.Combine(targetDir, "OptiScaler.ini");
        if (!File.Exists(iniPath)) return (false, false, "auto");
        try
        {
            var text = File.ReadAllText(iniPath);
            var fgOutput = IniText.Read(text, "FrameGen.FGOutput");
            var fgInput = IniText.Read(text, "FrameGen.FGInput");
            var interp = IniText.Read(text, "XeFG.InterpolationCount") ?? "1";
            if (!string.Equals(fgOutput, "xefg", StringComparison.OrdinalIgnoreCase))
            {
                return (false, false, "auto");
            }
            var fromGame = !string.Equals(fgInput, "upscaler", StringComparison.OrdinalIgnoreCase);
            return (true, fromGame, interp is "1" or "2" or "3" ? interp : "1");
        }
        catch
        {
            return (false, false, "auto");
        }
    }

    private static async Task DownloadAndCacheAsync(IProgress<string>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(CacheDir);
        var tempZip = Path.Combine(CacheDir, "xess-sdk.zip.tmp");
        try
        {
            progress?.Report($"Descargando Intel XeSS {XeSsSdkVersion} (XeFG MFG)...");
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GameEnhancerForWindows", "1.0"));
            using var resp = await client.GetAsync(XeSsSdkUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;

            await using (var src = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var dst = File.Create(tempZip))
            {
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
                        progress?.Report($"Descargando Intel XeSS {XeSsSdkVersion} (XeFG MFG)... {pct}%");
                    }
                }
            }

            progress?.Report("Extrayendo libxess_fg.dll y libxell.dll...");
            using var zip = ZipFile.OpenRead(tempZip);
            foreach (var dll in RequiredDlls)
            {
                var entry = zip.Entries.FirstOrDefault(e =>
                    e.Name.Equals(dll, StringComparison.OrdinalIgnoreCase)
                    && !e.FullName.Contains("debug", StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                {
                    throw new InvalidDataException($"No se encontró {dll} dentro de XeSS_SDK_{XeSsSdkVersion}.zip.");
                }
                entry.ExtractToFile(Path.Combine(CacheDir, dll), overwrite: true);
            }
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
        }
    }
}
