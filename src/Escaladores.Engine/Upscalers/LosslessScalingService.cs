using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.Win32;

namespace PanelDeControl.Hardware.Upscalers;

public sealed class LosslessMakoProfile
{
    // Lossless Scaling FG
    public bool LsfgEnabled { get; set; }
    public string LsfgType { get; set; } = "LSFG 3.0"; // LSFG 3.0, LSFG 2.3, LSFG 1.1
    public string Mode { get; set; } = "fixed"; // fixed, adaptive
    public int Multiplier { get; set; } = 2; // 2..6
    public int TargetFps { get; set; } = 120; // 30..240
    public int MaxMultiplier { get; set; } = 3; // 2..5
    public string FlowPreset { get; set; } = "balanced"; // quality, balanced, performance, fastest, manual
    public double FlowScale { get; set; } = 0.75; // 0.25..1.0
    public bool PerformanceMode { get; set; }
    public bool HdrSupport { get; set; }
    public bool AutoScale { get; set; } = true;

    // MAKO / Spatial Scaling (adapted to native Windows Lossless Scaling spatial scalers)
    public bool MakoSpatialEnabled { get; set; }
    public int MakoEngine { get; set; } = 5;
    public string MakoFgMode { get; set; } = "balanced";
    public string ScalingType { get; set; } = "LS1"; // LS1, FSR, NIS, SGSR, Off
    public double ScalingFactor { get; set; } = 1.5; // 1.0..2.0
    public double ScalingSharpness { get; set; } = 0.8; // 0.0..1.0
}

public sealed record LosslessStatus(
    bool Installed,
    string? ExePath,
    string? SettingsXmlPath,
    bool SettingsXmlExists);

/// <summary>
/// Native Windows integration for Lossless Scaling (Steam AppID 993090).
/// Syncs per-game LSFG &amp; Spatial Scaling profiles directly into Settings.xml using its exact schema
/// and silently manages LosslessScaling.exe in the background (minimized to tray) so the user does not
/// need to manually configure or switch between both apps.
/// </summary>
public sealed class LosslessScalingService
{
    public const string LosslessAppId = "993090";
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly Func<IReadOnlyList<string>> steamLibraries;
    private readonly string stateFile;
    private readonly object gate = new();
    private Dictionary<string, LosslessMakoProfile> profiles;

    public LosslessScalingService(Func<IReadOnlyList<string>> steamLibraries, string? statePath = null)
    {
        this.steamLibraries = steamLibraries;
        stateFile = statePath ?? Path.Combine(UpscalerPaths.Root, "lsfg-mako-profiles.json");
        profiles = LoadProfiles();
    }

    public LosslessStatus GetStatus()
    {
        string? exePath = null;
        var installed = false;
        try
        {
            foreach (var lib in steamLibraries())
            {
                var manifest = Path.Combine(lib, "steamapps", $"appmanifest_{LosslessAppId}.acf");
                if (File.Exists(manifest)) installed = true;

                var candidate = Path.Combine(lib, "steamapps", "common", "Lossless Scaling", "LosslessScaling.exe");
                if (File.Exists(candidate))
                {
                    exePath = candidate;
                    installed = true;
                    break;
                }
            }
        }
        catch { }

        var xmlPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lossless Scaling", "Settings.xml");
        return new LosslessStatus(installed, exePath, xmlPath, File.Exists(xmlPath));
    }

    public LosslessMakoProfile GetProfile(string appId)
    {
        lock (gate)
        {
            return profiles.TryGetValue(appId, out var existing) ? Clone(existing) : new LosslessMakoProfile();
        }
    }

    public bool SaveAndSyncProfile(string appId, string gameName, string? exeRelativePath, string? gameRoot, LosslessMakoProfile profile, out string? syncMessage)
    {
        bool anyActive;
        lock (gate)
        {
            profiles[appId] = Clone(profile);
            SaveProfiles();
            anyActive = profiles.Values.Any(p => p.LsfgEnabled || p.MakoSpatialEnabled);
        }

        return TrySyncToLosslessXml(gameName, exeRelativePath, gameRoot, profile, anyActive, out syncMessage);
    }

    public bool DisableWindowsStartup(out string message)
    {
        var status = GetStatus();
        var xmlPath = status.SettingsXmlPath;

        try
        {
            StopLosslessScaling();

            if (!string.IsNullOrEmpty(xmlPath) && File.Exists(xmlPath))
            {
                var backupPath = xmlPath + ".escaladores.bak";
                if (!File.Exists(backupPath))
                {
                    File.Copy(xmlPath, backupPath, overwrite: false);
                }

                var doc = XDocument.Load(xmlPath);
                var root = doc.Root;
                if (root is not null)
                {
                    SetElement(root, "StartAtWindowsStartup", "false");
                    WriteXmlAtomic(doc, xmlPath);
                }
            }

            try
            {
                using var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                if (runKey?.GetValue("Lossless Scaling") is not null)
                {
                    runKey.DeleteValue("Lossless Scaling", throwOnMissingValue: false);
                }
            }
            catch
            {
            }

            message = "Lossless Scaling desactivado del inicio de Windows:\n\n"
                + "• Iniciar con Windows: Desactivado\n"
                + "• Proceso en segundo plano: Detenido";
            return true;
        }
        catch (Exception ex)
        {
            message = $"No se pudo desactivar el inicio automático de Lossless Scaling: {ex.Message}";
            return false;
        }
    }

    public bool ConfigureRecommendedDefaults(out string message)
    {
        var status = GetStatus();
        if (!status.Installed || string.IsNullOrEmpty(status.ExePath))
        {
            message = "No se encontró Lossless Scaling instalado en tus bibliotecas de Steam (AppID 993090).";
            return false;
        }

        var xmlPath = status.SettingsXmlPath;
        if (string.IsNullOrEmpty(xmlPath) || !File.Exists(xmlPath))
        {
            message = "No se encontró Settings.xml de Lossless Scaling. Ábrelo una vez para que cree su configuración inicial.";
            return false;
        }

        try
        {
            var backupPath = xmlPath + ".escaladores.bak";
            if (!File.Exists(backupPath))
            {
                File.Copy(xmlPath, backupPath, overwrite: false);
            }

            StopLosslessScaling();

            var doc = XDocument.Load(xmlPath);
            var root = doc.Root;
            if (root is null)
            {
                message = "El archivo Settings.xml de Lossless Scaling está vacío o dañado.";
                return false;
            }

            // 1. Iniciar con Windows (y en segundo plano en la bandeja)
            SetElement(root, "StartAtWindowsStartup", "true");
            SetElement(root, "MinimizeToTray", "true");
            SetElement(root, "CloseToTray", "true");

            // 2. Modo rendimiento y ocultar contador de FPS en el perfil por defecto y perfiles guardados
            var profilesNode = root.Element("GameProfiles");
            if (profilesNode is not null)
            {
                foreach (var prof in profilesNode.Elements("Profile"))
                {
                    SetElement(prof, "LSFGSize", "PERFORMANCE");
                    SetElement(prof, "DrawFps", "false");
                }
            }

            WriteXmlAtomic(doc, xmlPath);

            // Registrar también en el inicio de Windows del usuario actual para garantizar el arranque
            try
            {
                using var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                runKey?.SetValue("Lossless Scaling", $"\"{status.ExePath}\"");
            }
            catch
            {
                // Settings.xml ya lleva StartAtWindowsStartup=true
            }

            LaunchLosslessScaling(minimized: true);
            message = "Lossless Scaling configurado correctamente:\n\n"
                + "• Iniciar con Windows: Activado (minimizado en bandeja)\n"
                + "• Modo rendimiento (LSFG): Activado\n"
                + "• Mostrar FPS: Desactivado";
            return true;
        }
        catch (Exception ex)
        {
            message = $"No se pudo configurar Lossless Scaling: {ex.Message}";
            return false;
        }
    }

    public bool LaunchLosslessScaling(bool minimized = false)
    {
        var status = GetStatus();
        if (!string.IsNullOrEmpty(status.ExePath) && File.Exists(status.ExePath))
        {
            Process.Start(new ProcessStartInfo(status.ExePath)
            {
                UseShellExecute = true,
                WindowStyle = minimized ? ProcessWindowStyle.Minimized : ProcessWindowStyle.Normal,
            });
            return true;
        }
        return false;
    }

    private bool TrySyncToLosslessXml(string gameName, string? exeRelativePath, string? gameRoot, LosslessMakoProfile profile, bool anyActiveProfile, out string? message)
    {
        var status = GetStatus();
        var xmlPath = status.SettingsXmlPath;
        if (string.IsNullOrEmpty(xmlPath) || !File.Exists(xmlPath))
        {
            message = "Perfil guardado en Escaladores. Abre Lossless Scaling una vez para inicializar Settings.xml.";
            return false;
        }

        try
        {
            var backupPath = xmlPath + ".escaladores.bak";
            if (!File.Exists(backupPath))
            {
                File.Copy(xmlPath, backupPath, overwrite: false);
            }

            // Close LosslessScaling.exe briefly before writing so it doesn't overwrite Settings.xml on exit,
            // then relaunch silently minimized to tray when any profile is active.
            var wasRunning = StopLosslessScaling();

            var doc = XDocument.Load(xmlPath);
            var root = doc.Root;
            var profilesNode = root?.Element("GameProfiles");
            if (root is null || profilesNode is null)
            {
                message = "Perfil guardado localmente (Settings.xml no contiene GameProfiles).";
                return false;
            }

            // Keep Lossless Scaling out of the way in the system tray when managed by Escaladores.
            SetElement(root, "MinimizeToTray", "true");
            SetElement(root, "CloseToTray", "true");

            var exeFull = !string.IsNullOrEmpty(gameRoot) && !string.IsNullOrEmpty(exeRelativePath)
                ? Path.GetFullPath(Path.Combine(gameRoot, exeRelativePath.Replace('/', Path.DirectorySeparatorChar)))
                : null;
            var filterPath = exeFull ?? gameName;

            var existing = profilesNode.Elements("Profile")
                .Skip(1) // Keep index 0 ("Por defecto") intact
                .FirstOrDefault(p =>
                    string.Equals(p.Element("Title")?.Value, gameName, StringComparison.OrdinalIgnoreCase)
                    || (exeFull is not null && string.Equals(p.Element("Path")?.Value, exeFull, StringComparison.OrdinalIgnoreCase)));

            var active = profile.LsfgEnabled || profile.MakoSpatialEnabled;
            if (!active)
            {
                existing?.Remove();
                WriteXmlAtomic(doc, xmlPath);

                if (wasRunning && anyActiveProfile)
                {
                    LaunchLosslessScaling(minimized: true);
                }

                message = anyActiveProfile
                    ? "Perfil desactivado y sincronizado en segundo plano."
                    : "Perfil desactivado (Lossless Scaling detenido al no quedar perfiles activos).";
                return true;
            }

            if (existing is null)
            {
                // Clone the default profile so all required Lossless Scaling XML fields are valid.
                var template = profilesNode.Elements("Profile").FirstOrDefault();
                existing = template is not null ? new XElement(template) : new XElement("Profile");
                profilesNode.Add(existing);
            }

            SetElement(existing, "Title", gameName);
            SetElement(existing, "Path", filterPath);
            SetElement(existing, "AutoScale", profile.AutoScale ? "true" : "false");
            SetElement(existing, "AutoScaleDelay", profile.AutoScale ? "3" : "0");
            SetElement(existing, "HdrSupport", profile.HdrSupport ? "true" : "false");

            if (profile.LsfgEnabled)
            {
                var fgVal = profile.LsfgType switch
                {
                    "LSFG 2.3" => "LSFG23",
                    "LSFG 1.1" => "LSFG11",
                    _ => "LSFG3",
                };
                SetElement(existing, "FrameGeneration", fgVal);
                SetElement(existing, "LSFG3Mode1", profile.Mode == "adaptive" ? "ADAPTIVE" : "FIXED");
                SetElement(existing, "LSFG3Multiplier", profile.Multiplier.ToString(CultureInfo.InvariantCulture));
                SetElement(existing, "LSFG3Target", profile.TargetFps.ToString(CultureInfo.InvariantCulture));
                SetElement(existing, "LSFGFlowScale", ((int)Math.Round(profile.FlowScale * 100)).ToString(CultureInfo.InvariantCulture));
                SetElement(existing, "LSFGSize", profile.PerformanceMode ? "PERFORMANCE" : "DEFAULT");
                SetElement(existing, "LSFG2Mode", $"X{Math.Clamp(profile.Multiplier, 2, 4)}");
            }
            else
            {
                SetElement(existing, "FrameGeneration", "Off");
            }

            if (profile.MakoSpatialEnabled)
            {
                SetElement(existing, "ScalingType", profile.ScalingType);
                SetElement(existing, "ScaleFactor", profile.ScalingFactor.ToString("0.0", CultureInfo.InvariantCulture));
                var sharpInt = (int)Math.Round(profile.ScalingSharpness * 10);
                SetElement(existing, "Sharpness", sharpInt.ToString(CultureInfo.InvariantCulture));
                SetElement(existing, "LS1Sharpness", Math.Clamp(sharpInt / 2, 0, 5).ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                SetElement(existing, "ScalingType", "Off");
            }

            WriteXmlAtomic(doc, xmlPath);

            // Auto-start Lossless Scaling silently minimized in the background so AutoScale triggers automatically on game launch.
            var started = LaunchLosslessScaling(minimized: true);
            message = started
                ? "✓ Perfil aplicado y Lossless Scaling activado en segundo plano (se aplicará automáticamente al abrir el juego)."
                : "✓ Perfil sincronizado con Settings.xml.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Perfil guardado localmente (error al sincronizar Settings.xml: {ex.Message}).";
            return false;
        }
    }

    private static bool StopLosslessScaling()
    {
        var stopped = false;
        try
        {
            foreach (var proc in Process.GetProcessesByName("LosslessScaling"))
            {
                try
                {
                    stopped = true;
                    proc.CloseMainWindow();
                    if (!proc.WaitForExit(1200))
                    {
                        proc.Kill();
                        proc.WaitForExit(1200);
                    }
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch { }
        return stopped;
    }

    private static void WriteXmlAtomic(XDocument doc, string xmlPath)
    {
        var tmp = xmlPath + ".tmp";
        doc.Save(tmp);
        File.Move(tmp, xmlPath, overwrite: true);
    }

    private static void SetElement(XElement parent, string name, string value)
    {
        var el = parent.Element(name);
        if (el is null)
        {
            parent.Add(new XElement(name, value));
        }
        else
        {
            el.Value = value;
        }
    }

    private Dictionary<string, LosslessMakoProfile> LoadProfiles()
    {
        try
        {
            if (File.Exists(stateFile))
            {
                return JsonSerializer.Deserialize<Dictionary<string, LosslessMakoProfile>>(File.ReadAllText(stateFile), JsonOpts)
                    ?? new(StringComparer.Ordinal);
            }
        }
        catch { }
        return new(StringComparer.Ordinal);
    }

    private void SaveProfiles()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(stateFile)!);
        var tmp = stateFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(profiles, JsonOpts));
        File.Move(tmp, stateFile, overwrite: true);
    }

    private static LosslessMakoProfile Clone(LosslessMakoProfile p) =>
        JsonSerializer.Deserialize<LosslessMakoProfile>(JsonSerializer.Serialize(p)) ?? new();
}
