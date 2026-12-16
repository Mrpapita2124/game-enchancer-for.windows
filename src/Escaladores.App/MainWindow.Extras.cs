using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PanelDeControl.Core.Upscalers;
using PanelDeControl.Hardware.Upscalers;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Image = System.Windows.Controls.Image;
using Orientation = System.Windows.Controls.Orientation;

namespace Escaladores.App;

public partial class MainWindow
{
    private string selectedOptiScalerRelease = "recommended";
    private bool eclipseBusy;
    private bool loadingLsfgUi;

    private void InitExtrasControls()
    {
        LsfgTypeComboBox.ItemsSource = new[] { "LSFG 3.0", "LSFG 2.3", "LSFG 1.1" };
        LsfgModeComboBox.ItemsSource = new[] { "Fijo (Multiplicador)", "Adaptativo (FPS objetivo)" };
        LsfgMultiplierComboBox.ItemsSource = new[] { "×2", "×3", "×4", "×5", "×6" };
        LsfgFlowPresetComboBox.ItemsSource = new[]
        {
            "Calidad (100%)",
            "Equilibrado (75%)",
            "Rendimiento (50%)",
            "Más rápido (25%)",
            "Manual",
        };
        MakoScalingTypeComboBox.ItemsSource = new[] { "LS1", "FSR", "NIS", "SGSR" };

        OptiMfgMultiplierComboBox.Items.Clear();
        OptiMfgMultiplierComboBox.Items.Add(new ComboBoxItem { Content = "Nativo del juego (reemplaza FG sin MFG de OptiScaler)", Tag = "auto" });
        OptiMfgMultiplierComboBox.Items.Add(new ComboBoxItem { Content = "×2 (forzar 1 fotograma generado)", Tag = "1" });
        OptiMfgMultiplierComboBox.Items.Add(new ComboBoxItem { Content = "×3 (MFG — requiere XeFG / DLSS Enabler / RTX 50)", Tag = "2" });
        OptiMfgMultiplierComboBox.Items.Add(new ComboBoxItem { Content = "×4 (MFG — requiere XeFG / DLSS Enabler / RTX 50)", Tag = "3" });
        OptiMfgMultiplierComboBox.SelectedIndex = 0;
    }

    // ---- OptiScaler Release Channel ----

    private void ReleaseChannel_Click(object sender, RoutedEventArgs e)
    {
        if (jobRunning || sender is not Button { Tag: string release }) return;
        selectedOptiScalerRelease = release;
        UpdateReleaseChannelChips();
    }

    private void UpdateReleaseChannelChips()
    {
        var isOpti = !spatialMode && detail is { Install: null }
            && detail.Builds.FirstOrDefault(b => b.Id == selectedBuild) is { Engine: null or "optiscaler" };
        ReleaseChannelPanel.Visibility = isOpti ? Visibility.Visible : Visibility.Collapsed;
        MarkChip(ReleaseRecButton, selectedOptiScalerRelease == "recommended");
        MarkChip(ReleaseStableButton, selectedOptiScalerRelease == "stable");
        MarkChip(ReleaseNightlyButton, selectedOptiScalerRelease == "nightly");
        ReleaseRecButton.IsEnabled = !jobRunning;
        ReleaseStableButton.IsEnabled = !jobRunning;
        ReleaseNightlyButton.IsEnabled = !jobRunning;
    }

    // ---- Eclipse Optimization Mods (Nexus Mods / Official Pack) ----

    private void RenderEclipseCard(bool clearStatus = true)
    {
        EclipseActionsPanel.Children.Clear();
        if (clearStatus) EclipseStatusText.Visibility = Visibility.Collapsed;

        if (selectedAppId is not { } appId || detail is null || !runtime.Eclipse.IsSupported(appId))
        {
            EclipseCard.Visibility = Visibility.Collapsed;
            return;
        }

        var steamApp = runtime.FindSteamGame(appId);
        if (steamApp is null)
        {
            EclipseCard.Visibility = Visibility.Collapsed;
            return;
        }

        var status = runtime.Eclipse.GetStatus(appId, steamApp.Root, steamApp.BuildId);
        if (status is null)
        {
            EclipseCard.Visibility = Visibility.Collapsed;
            return;
        }

        EclipseCard.Visibility = Visibility.Visible;
        var idle = !eclipseBusy && !jobRunning && !gameBusy;
        var inactive = status.State == "off";

        EclipseStateText.Text = status.State switch
        {
            "active" => "Activo",
            "changed" => "Modificado",
            _ => "Desactivado",
        };
        EclipseStateText.Foreground = (System.Windows.Media.Brush)FindResource(status.State switch
        {
            "active" => "SuccessBrush",
            "changed" => "WarnBrush",
            _ => "TextSecondaryBrush",
        });

        EclipseCaptionText.Text = status.State == "changed"
            ? "Algún archivo cambió externamente. Desactívalo para restaurar los originales."
            : inactive && status.Older
                ? $"Tu compilación de Steam es más nueva que la probada ({status.TestedBuild}). Siempre es reversible."
                : status.IsDirectDownload
                    ? "Pack oficial Eclipse compatible con este juego (copia de seguridad reversible)."
                    : "Mod Eclipse disponible en Nexus Mods (copia de seguridad reversible).";

        if (inactive)
        {
            var suggested = runtime.Eclipse.FindSuggestedArchive(appId);
            if (!string.IsNullOrEmpty(suggested))
            {
                var fileName = Path.GetFileName(suggested);
                var useBtn = MakeActionButton($"⚡ Aplicar de Descargas: {ShortName(fileName)}", idle, () => _ = ApplyEclipseAsync(appId, steamApp.Root, steamApp.BuildId, suggested));
                useBtn.Style = (Style)FindResource("PrimaryButtonStyle");
                EclipseActionsPanel.Children.Add(useBtn);
            }

            var dlLabel = status.IsDirectDownload ? "⬇ Descargar pack Eclipse" : "🌐 Descargar en Nexus Mods";
            EclipseActionsPanel.Children.Add(MakeActionButton(dlLabel, idle, () => OpenExternalUri(new Uri(status.Url))));
            EclipseActionsPanel.Children.Add(MakeActionButton("📂 Elegir archivo (.zip / .7z / .rar)...", idle, () => PickAndApplyEclipse(appId, steamApp.Root, steamApp.BuildId)));
        }
        else
        {
            var disableBtn = MakeActionButton("Desactivar mod Eclipse y restaurar originales", idle, () => _ = DisableEclipseAsync(appId, steamApp.Root, steamApp.BuildId));
            disableBtn.Style = (Style)FindResource("DangerButtonStyle");
            EclipseActionsPanel.Children.Add(disableBtn);
        }
    }

    private void PickAndApplyEclipse(string appId, string gameRoot, string? buildId)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Seleccionar archivo del mod Eclipse",
            Filter = "Archivos comprimidos (*.zip;*.7z;*.rar)|*.zip;*.7z;*.rar|Todos los archivos (*.*)|*.*",
            InitialDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        };
        if (dialog.ShowDialog(this) == true)
        {
            _ = ApplyEclipseAsync(appId, gameRoot, buildId, dialog.FileName);
        }
    }

    private async Task ApplyEclipseAsync(string appId, string gameRoot, string? buildId, string archivePath)
    {
        eclipseBusy = true;
        ShowEclipseStatus("Extrayendo, validando y respaldando archivos originales...", isError: false);
        RenderEclipseCard(clearStatus: false);
        try
        {
            await Task.Run(() => runtime.Eclipse.Enable(appId, gameRoot, buildId, archivePath, runtime.GetRunningImages));
            ShowEclipseStatus("✓ Mod Eclipse activado con copia de seguridad reversible.", isError: false);
        }
        catch (EclipseModException ex)
        {
            var msg = ex.Code switch
            {
                "game_running" => "Cierra el juego antes de aplicar el mod Eclipse.",
                "conflict" => "Ya existe un mod Eclipse instalado para este juego.",
                "layout" => string.IsNullOrEmpty(ex.Message) || ex.Message == "layout"
                    ? "El archivo seleccionado no coincide con el paquete Eclipse esperado (o SHA-256 distinto)."
                    : $"Estructura/archivo no válido: {ex.Message}",
                _ => $"Error: {ex.Message}",
            };
            ShowEclipseStatus(msg, isError: true);
        }
        catch (Exception ex)
        {
            ShowEclipseStatus($"Error al instalar el mod Eclipse: {ex.Message}", isError: true);
        }
        finally
        {
            eclipseBusy = false;
            RenderEclipseCard(clearStatus: false);
        }
    }

    private async Task DisableEclipseAsync(string appId, string gameRoot, string? buildId)
    {
        eclipseBusy = true;
        ShowEclipseStatus("Restaurando archivos originales...", isError: false);
        RenderEclipseCard(clearStatus: false);
        try
        {
            await Task.Run(() => runtime.Eclipse.Disable(appId, gameRoot, buildId, runtime.GetRunningImages));
            ShowEclipseStatus("✓ Mod Eclipse desactivado y originales restaurados.", isError: false);
        }
        catch (EclipseModException ex)
        {
            ShowEclipseStatus(ex.Code == "game_running" ? "Cierra el juego antes de restaurar." : $"Error: {ex.Message}", isError: true);
        }
        catch (Exception ex)
        {
            ShowEclipseStatus($"Error al restaurar: {ex.Message}", isError: true);
        }
        finally
        {
            eclipseBusy = false;
            RenderEclipseCard(clearStatus: false);
        }
    }

    private void ShowEclipseStatus(string text, bool isError)
    {
        EclipseStatusText.Text = text;
        EclipseStatusText.Foreground = (System.Windows.Media.Brush)FindResource(isError ? "WarnBrush" : "SuccessBrush");
        EclipseStatusText.Visibility = Visibility.Visible;
    }

    // ---- OptiScaler Wiki Facts ----

    private void RenderWikiCard()
    {
        var recipe = detail?.Recipe;
        var hasWarning = recipe?.Status is "partial" or "broken";
        var hasPage = !string.IsNullOrWhiteSpace(recipe?.Page);
        if (!hasWarning && !hasPage)
        {
            WikiCard.Visibility = Visibility.Collapsed;
            return;
        }

        WikiCard.Visibility = Visibility.Visible;
        if (hasWarning)
        {
            WikiStatusText.Text = recipe!.Status == "broken"
                ? "La Wiki de OptiScaler indica problemas graves conocidos con este juego."
                : "La Wiki de OptiScaler indica compatibilidad parcial; consulta la guía si ves fallos visuales.";
            WikiStatusText.Visibility = Visibility.Visible;
        }
        else
        {
            WikiStatusText.Visibility = Visibility.Collapsed;
        }
        WikiOpenButton.Visibility = hasPage ? Visibility.Visible : Visibility.Collapsed;
    }

    private void WikiOpenButton_Click(object sender, RoutedEventArgs e)
    {
        if (detail?.Recipe?.Page is not { Length: > 0 } page) return;
        OpenExternalUri(new Uri("https://github.com/optiscaler/OptiScaler/wiki/" + Uri.EscapeDataString(page)));
    }

    // ---- Unified Frame Generation (FrameGenRow.tsx) & Mako Spatial Scaling (MakoScaling.tsx) ----

    private void RenderUnifiedFrameGenAndMako()
    {
        if (selectedAppId is not { } appId || detail is null)
        {
            FrameGenCard.Visibility = Visibility.Collapsed;
            return;
        }

        FrameGenCard.Visibility = Visibility.Visible;
        LsfgSaveStatusText.Visibility = Visibility.Collapsed;
        MakoSpatialStatusText.Visibility = Visibility.Collapsed;

        var status = runtime.Lossless.GetStatus();
        LsfgStatusBadgeText.Text = status.Installed
            ? (status.SettingsXmlExists
                ? "✓ Lossless Scaling detectado (sincronización automática con Settings.xml)"
                : "✓ Lossless Scaling instalado (ábrelo una vez para crear Settings.xml)")
            : "Lossless Scaling (Steam AppID 993090) no detectado en tus bibliotecas de Steam";
        LaunchLosslessButton.Content = status.Installed ? "Abrir Lossless Scaling" : "Ver en Steam";

        var profile = runtime.Lossless.GetProfile(appId);
        loadingLsfgUi = true;
        try
        {
            // Populate Mako Spatial controls
            MakoScalingTypeComboBox.SelectedItem = profile.ScalingType;
            MakoScaleFactorSlider.Value = Math.Clamp(profile.ScalingFactor, 1.0, 2.0);
            MakoScaleFactorText.Text = $"{MakoScaleFactorSlider.Value:0.0}×";
            MakoSharpnessSlider.Value = Math.Clamp(Math.Round(profile.ScalingSharpness * 100), 0, 100);
            MakoSharpnessText.Text = $"{(int)MakoSharpnessSlider.Value}%";
            MakoSpatialDeactivateButton.Visibility = profile.MakoSpatialEnabled ? Visibility.Visible : Visibility.Collapsed;
            MakoSpatialActivateButton.Content = profile.MakoSpatialEnabled ? "Guardar cambios de Mako" : "Activar Mako (Escalado Espacial)";

            // Frame Generation selector: Off | OptiScaler routes (Game DLSS-G->FSR, OptiFG, ANR, Helix FG) | Lossless Scaling
            UnifiedFgComboBox.Items.Clear();
            UnifiedFgComboBox.Items.Add(new ComboBoxItem { Content = "Desactivada", Tag = "off" });

            var install = detail.Install;
            var optiInstalled = install is { Status: UpscalerGameStates.Installed, Engine: "optiscaler" };
            var optiSelected = !spatialMode && (optiInstalled || detail.Builds.FirstOrDefault(b => b.Id == selectedBuild) is { Engine: null or "optiscaler" });
            var choosingAddon = ChoosingAddonBeforeInstall();
            var installedProvider = install?.FgProvider ?? (install?.Anr == true ? "anr" : null);

            if (optiSelected)
            {
                foreach (var route in Routes)
                {
                    var isAddon = UpscalerPlanner.IsFrameGenAddon(route);
                    var addonSupported = detail.FgAddonRoutes?.Contains(route) == true
                        || (optiInstalled && installedProvider == route);
                    var showRoute = isAddon ? addonSupported : true;
                    if (showRoute)
                    {
                        var routeName = route switch
                        {
                            "game" => "Juego (FSR FG / DLSS-G)",
                            "optiscaler" => "OptiFG (OptiScaler con HUDFix)",
                            "anr" => "ANR (Desbloquea DLSS FG nativo ×2)",
                            _ => Localization.Get("UpscalersRoute_" + route),
                        };
                        UnifiedFgComboBox.Items.Add(new ComboBoxItem
                        {
                            Content = $"🔷 OptiScaler · {routeName}",
                            Tag = "opti:" + route,
                        });
                    }
                }

                if (optiInstalled)
                {
                    UnifiedFgComboBox.Items.Add(new ComboBoxItem
                    {
                        Content = "⚡ OptiScaler · XeFG / MFG (Incrustado — ×2 / ×3 / ×4 en AMD)",
                        Tag = "xefg:opti",
                    });
                    UnifiedFgComboBox.Items.Add(new ComboBoxItem
                    {
                        Content = "⚡ OptiScaler · XeFG / MFG (Desde menú del juego — ×2 / ×3 / ×4)",
                        Tag = "xefg:game",
                    });
                }
            }

            UnifiedFgComboBox.Items.Add(new ComboBoxItem { Content = "🦆 Lossless Scaling (LSFG)", Tag = "lsfg" });

            var targetDir = ResolveOptiTargetDir(appId);
            var xeState = optiInstalled && targetDir is not null ? runtime.XeFg.ReadXeFgIniState(targetDir) : (Active: false, FromGame: false, InterpCount: "auto");

            var currentTag = profile.LsfgEnabled
                ? "lsfg"
                : xeState.Active
                    ? (xeState.FromGame ? "xefg:game" : "xefg:opti")
                    : (frameGenOn && !string.IsNullOrEmpty(selectedRoute) ? "opti:" + selectedRoute : "off");
            if (xeState.Active)
            {
                loadedOptiMfg = xeState.InterpCount;
                selectedOptiMfg = xeState.InterpCount;
            }
            var idx = 0;
            for (var i = 0; i < UnifiedFgComboBox.Items.Count; i++)
            {
                if (UnifiedFgComboBox.Items[i] is ComboBoxItem ci && Equals(ci.Tag, currentTag))
                {
                    idx = i;
                    break;
                }
            }
            UnifiedFgComboBox.SelectedIndex = idx;

            // Populate LSFG / Mako FG controls
            LsfgTypeComboBox.SelectedItem = profile.LsfgType is "LSFG 3.0" or "LSFG 2.3" or "LSFG 1.1" ? profile.LsfgType : "LSFG 3.0";
            LsfgModeComboBox.SelectedIndex = profile.Mode == "adaptive" ? 1 : 0;
            LsfgMultiplierComboBox.SelectedIndex = Math.Clamp(profile.Multiplier - 2, 0, 4);
            LsfgTargetFpsSlider.Value = Math.Clamp(profile.TargetFps, 30, 240);
            LsfgTargetFpsText.Text = $"{(int)LsfgTargetFpsSlider.Value} FPS";
            LsfgFlowPresetComboBox.SelectedIndex = profile.FlowPreset switch
            {
                "quality" => 0,
                "balanced" => 1,
                "performance" => 2,
                "fastest" => 3,
                _ => 4,
            };
            LsfgFlowSlider.Value = Math.Clamp(Math.Round(profile.FlowScale * 100), 25, 100);
            LsfgFlowValueText.Text = $"{(int)LsfgFlowSlider.Value}%";
            LsfgPerformanceCheckBox.IsChecked = profile.PerformanceMode;
            LsfgHdrCheckBox.IsChecked = profile.HdrSupport;
            LsfgAutoScaleCheckBox.IsChecked = profile.AutoScale;
        }
        finally
        {
            loadingLsfgUi = false;
        }

        UpdateUnifiedFgVisibility();
    }

    private string CurrentUnifiedFgTag() =>
        (UnifiedFgComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "off";

    private void UnifiedFgComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loadingLsfgUi || detail is null) return;

        var tag = CurrentUnifiedFgTag();
        if (tag.StartsWith("opti:", StringComparison.Ordinal))
        {
            var route = tag.Substring(5);
            frameGenOn = true;
            selectedRoute = route;
            if (ChoosingAddonBeforeInstall())
            {
                var entry = detail.Builds.FirstOrDefault(b => b.Id == selectedBuild);
                if (entry?.FgAddonCapable != true && detail.FgAddonBuild is not null)
                {
                    selectedBuild = detail.FgAddonBuild;
                    selectedModel = detail.Builds.FirstOrDefault(b => b.Id == selectedBuild)?.Models.FirstOrDefault();
                }
            }

            // Disable LSFG if switching to OptiScaler FG
            if (selectedAppId is not null)
            {
                var existing = runtime.Lossless.GetProfile(selectedAppId);
                if (existing.LsfgEnabled)
                {
                    existing.LsfgEnabled = false;
                    var steamApp = runtime.FindSteamGame(selectedAppId);
                    runtime.Lossless.SaveAndSyncProfile(selectedAppId, detail.Game.Name, detail.Exe, steamApp?.Root, existing, out _);
                    RenderGamesList();
                }
            }
        }
        else if (tag == "off")
        {
            frameGenOn = false;
            if (selectedAppId is not null)
            {
                var existing = runtime.Lossless.GetProfile(selectedAppId);
                if (existing.LsfgEnabled)
                {
                    existing.LsfgEnabled = false;
                    var steamApp = runtime.FindSteamGame(selectedAppId);
                    runtime.Lossless.SaveAndSyncProfile(selectedAppId, detail.Game.Name, detail.Exe, steamApp?.Root, existing, out _);
                    RenderGamesList();
                }
            }
        }
        else if (tag == "lsfg")
        {
            frameGenOn = false;
        }

        UpdateUnifiedFgVisibility();
        RenderSettings();
    }

    private bool OptiMfgChanged() =>
        !string.Equals(selectedOptiMfg, loadedOptiMfg, StringComparison.OrdinalIgnoreCase);

    private void SyncOptiMfgFromIni()
    {
        var xefg = iniSchema?.FirstOrDefault(s => string.Equals(s.Name, "XeFG", StringComparison.OrdinalIgnoreCase));
        var xefgRaw = xefg?.Keys.FirstOrDefault(k => string.Equals(k.Key, "InterpolationCount", StringComparison.OrdinalIgnoreCase))?.Value;
        var dlssg = iniSchema?.FirstOrDefault(s => string.Equals(s.Name, "DLSSG", StringComparison.OrdinalIgnoreCase));
        var raw = xefgRaw is "1" or "2" or "3" ? xefgRaw
            : dlssg?.Keys.FirstOrDefault(k => string.Equals(k.Key, "InterpolationCount", StringComparison.OrdinalIgnoreCase))?.Value;
        var norm = raw is "1" or "2" or "3" ? raw : "auto";
        loadedOptiMfg = norm;
        selectedOptiMfg = norm;

        loadingLsfgUi = true;
        try
        {
            var idx = 0;
            for (var i = 0; i < OptiMfgMultiplierComboBox.Items.Count; i++)
            {
                if (OptiMfgMultiplierComboBox.Items[i] is ComboBoxItem ci && Equals(ci.Tag, norm))
                {
                    idx = i;
                    break;
                }
            }
            OptiMfgMultiplierComboBox.SelectedIndex = idx;
        }
        finally
        {
            loadingLsfgUi = false;
        }
    }

    private void OptiMfgMultiplierComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loadingLsfgUi) return;
        selectedOptiMfg = (OptiMfgMultiplierComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
        UpdateUnifiedFgVisibility();
        RenderSettings();
    }

    private async Task<bool> ApplyOptiMfgIniAsync(string appId, string interpValue)
    {
        var anyOk = false;
        var keys = new[]
        {
            "DLSSG.InterpolationCount",
            "DLSSG.OverrideInterpolationCount",
            "FlipMeter.InterpolationCount",
            "XeFG.InterpolationCount",
            "XeFG.OverrideInterpolationCount",
        };
        foreach (var key in keys)
        {
            var r = await runtime.SendAsync(UpscalersRequest.SetIni(appId, key, interpValue, Experimental));
            if (r.Status == UpscalersResponseStatus.Ok) anyOk = true;
        }

        if (anyOk)
        {
            loadedOptiMfg = interpValue;
            iniSchema = null;
            await LoadIniAsync();
        }
        return anyOk;
    }

    private bool NeedsFgAddonReinstall()
    {
        var install = detail?.Install;
        if (install is not { Status: UpscalerGameStates.Installed, Engine: "optiscaler" }) return false;
        var tag = CurrentUnifiedFgTag();
        if (!tag.StartsWith("opti:", StringComparison.Ordinal)) return false;
        var route = tag.Substring(5);
        if (!UpscalerPlanner.IsFrameGenAddon(route)) return false;
        var installedProvider = install.FgProvider ?? (install.Anr == true ? "anr" : null);
        return !string.Equals(installedProvider, route, StringComparison.Ordinal);
    }

    private async Task ReinstallWithFgAddonAsync(string appId, string addonRoute)
    {
        if (jobRunning || detail is null) return;
        var targetBuild = detail.FgAddonBuild ?? selectedBuild ?? "fsr-4.1.2-beta";
        var targetModel = detail.Install?.Model ?? selectedModel ?? detail.Builds.FirstOrDefault(b => b.Id == targetBuild)?.Models.FirstOrDefault();
        var targetQuality = useGameQuality ? null : (selectedQuality.Length > 0 ? selectedQuality : detail.Install?.Quality);
        var antiCheat = AntiCheatConfirmed();
        var release = selectedOptiScalerRelease != "recommended" ? selectedOptiScalerRelease : null;

        ShowResult(string.Empty, true);
        jobRunning = true;
        jobKind = "install";
        jobAppId = appId;
        ShowProgress(null);
        UpdateActionState();

        // 1. Uninstall current OptiScaler cleanly
        var uninst = await runtime.SendAsync(UpscalersRequest.Uninstall(appId, Experimental));
        if (uninst.Status != UpscalersResponseStatus.Ok)
        {
            jobRunning = false;
            HideProgress();
            ShowResult(Localization.ErrorMessage(uninst.ErrorCode), false);
            UpdateActionState();
            return;
        }

        if (uninst.Job is not null)
        {
            while (true)
            {
                await Task.Delay(400);
                var j = await runtime.SendAsync(UpscalersRequest.Job());
                if (j.Job is { State: UpscalerJobStates.Running })
                {
                    ShowProgress(j.Job);
                    continue;
                }
                if (j.Job?.State == UpscalerJobStates.Error)
                {
                    jobRunning = false;
                    HideProgress();
                    ShowResult(Localization.ErrorMessage(j.Job.Error), false);
                    UpdateActionState();
                    return;
                }
                break;
            }
        }

        // 2. Reinstall with the selected FG addon (ANR / Helix FG)
        var req = UpscalersRequest.Install(
            appId,
            targetBuild,
            targetQuality,
            targetModel,
            Experimental,
            detail.Install?.Sharpness,
            frameGen: true,
            frameGenRoute: addonRoute,
            confirmAntiCheat: antiCheat,
            optiScalerRelease: release);

        var inst = await runtime.SendAsync(req);
        if (inst.Status == UpscalersResponseStatus.Ok && inst.Job is { } job)
        {
            ShowProgress(job);
            pollTimer.Start();
            return;
        }

        jobRunning = false;
        HideProgress();
        ShowResult(Localization.ErrorMessage(inst.ErrorCode), false);
        UpdateActionState();
    }

    private string? ResolveOptiTargetDir(string appId)
    {
        var steamApp = runtime.FindSteamGame(appId);
        if (steamApp is null || string.IsNullOrEmpty(detail?.Exe)) return null;
        var fullExe = Path.Combine(steamApp.Root, detail.Exe.Replace('/', Path.DirectorySeparatorChar));
        return Path.GetDirectoryName(fullExe);
    }

    private async Task ApplyXeFgMfgAsync(string appId, bool fromGameMenu)
    {
        if (detail is null || settingsBusy || jobRunning) return;
        var targetDir = ResolveOptiTargetDir(appId);
        if (string.IsNullOrEmpty(targetDir))
        {
            ShowResult("No se pudo localizar la carpeta del ejecutable del juego.", false);
            return;
        }

        settingsBusy = true;
        RenderSettings();
        try
        {
            var progress = new Progress<string>(msg =>
            {
                OptiFgHintText.Text = msg;
                ShowResult(msg, true);
            });
            await runtime.XeFg.EnsureInstalledInAsync(targetDir, progress);

            // Pick best game FG input when controlled from game menu
            var hasDlssg = detail.Inputs.Any(i => string.Equals(i.Kind, "dlssg", StringComparison.OrdinalIgnoreCase));
            var hasFsrFg = detail.Inputs.Any(i => string.Equals(i.Kind, "fsr31", StringComparison.OrdinalIgnoreCase));
            var gameInput = detail.Install?.Anr == true ? "nvngxfg"
                : hasDlssg ? "dlssg"
                : hasFsrFg ? "fsrfg"
                : "upscaler";

            var interp = selectedOptiMfg is "1" or "2" or "3" ? selectedOptiMfg : "2";
            selectedOptiMfg = interp;
            loadedOptiMfg = interp;
            runtime.XeFg.ApplyXeFgIni(targetDir, fromGameMenu, gameInput, interp);

            iniSchema = null;
            await LoadIniAsync();
            var multLabel = interp switch { "2" => "×3", "3" => "×4", _ => "×2" };
            ShowResult($"✓ XeFG MFG ({multLabel}) instalado y configurado con Intel XeSS 3 (libxess_fg.dll + libxell.dll).", true);
        }
        catch (Exception ex)
        {
            ShowResult($"Error al configurar XeFG MFG: {ex.Message}", false);
        }
        finally
        {
            settingsBusy = false;
            UpdateActionState();
            RenderSettings();
            UpdateUnifiedFgVisibility();
        }
    }

    private void UpdateUnifiedFgVisibility()
    {
        var tag = CurrentUnifiedFgTag();
        var isOpti = tag.StartsWith("opti:", StringComparison.Ordinal);
        var isXeFg = tag.StartsWith("xefg:", StringComparison.Ordinal);
        var isLsfg = tag == "lsfg";
        var optiInstalled = detail?.Install is { Status: UpscalerGameStates.Installed, Engine: "optiscaler" };
        var turningOffInstalledOptiFg = tag == "off" && optiInstalled && detail?.Install?.FrameGen == true;

        OptiFgSubPanel.Visibility = isOpti || isXeFg || turningOffInstalledOptiFg ? Visibility.Visible : Visibility.Collapsed;
        var selectedOptiRoute = isOpti ? tag.Substring(5) : string.Empty;
        OptiMfgPanel.Visibility = (isOpti || isXeFg) && optiInstalled && !NeedsFgAddonReinstall() ? Visibility.Visible : Visibility.Collapsed;
        if (OptiMfgNoteText is not null)
        {
            OptiMfgNoteText.Text = isXeFg
                ? "Intel XeSS 3 (XeFG) funciona en GPUs AMD, Intel y NVIDIA con multigeneración real ×2 / ×3 / ×4. Al pulsar el botón se descargan e instalan automáticamente libxess_fg.dll y libxell.dll."
                : selectedOptiRoute == "anr"
                    ? "Nota: ANR reemplaza el DLSS FG del juego con generación normal (×2) controlada por el juego; no soporta MFG ×3/×4. Para MFG ×3/×4 en AMD dentro de OptiScaler, elige «XeFG / MFG» arriba."
                    : "«Nativo del juego» reemplaza el FG sin forzar multigeneración (el juego controla el FG). Para MFG ×3/×4 en AMD dentro de OptiScaler, elige «XeFG / MFG» arriba.";
        }
        if (turningOffInstalledOptiFg)
        {
            OptiFgHintText.Text = "Pulsa Aplicar para desactivar la Generación de frames en el OptiScaler instalado.";
            ApplyOptiFgButton.Content = "Desactivar Generación de frames en OptiScaler";
            ApplyOptiFgButton.Visibility = Visibility.Visible;
        }
        else if (isXeFg)
        {
            var targetDir = selectedAppId is not null ? ResolveOptiTargetDir(selectedAppId) : null;
            var hasDlls = targetDir is not null && runtime.XeFg.IsInstalledIn(targetDir);
            var xeState = targetDir is not null ? runtime.XeFg.ReadXeFgIniState(targetDir) : (Active: false, FromGame: false, InterpCount: "auto");
            var wantFromGame = tag == "xefg:game";
            var wantInterp = selectedOptiMfg is "1" or "2" or "3" ? selectedOptiMfg : "2";
            var alreadyXeActive = hasDlls && xeState.Active && xeState.FromGame == wantFromGame && xeState.InterpCount == wantInterp;

            if (alreadyXeActive)
            {
                var multLabel = wantInterp switch { "2" => "×3", "3" => "×4", _ => "×2" };
                OptiFgHintText.Text = wantFromGame
                    ? $"✓ XeFG MFG ({multLabel}) activo y controlado desde el menú del juego (libxess_fg.dll instalado)."
                    : $"✓ XeFG MFG ({multLabel}) activo e incrustado desde OptiScaler (pulsa Insert en el juego para ajustar).";
                ApplyOptiFgButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                OptiFgHintText.Text = hasDlls
                    ? "Pulsa el botón para aplicar XeFG MFG y el multiplicador seleccionado en OptiScaler.ini."
                    : "Al pulsar el botón se descargará Intel XeSS 3.0.2 (libxess_fg.dll + libxell.dll) y se activará XeFG MFG automáticamente.";
                ApplyOptiFgButton.Content = hasDlls
                    ? "Aplicar XeFG MFG en OptiScaler"
                    : "Instalar Intel XeSS 3 (XeFG MFG) y aplicar";
                ApplyOptiFgButton.Visibility = Visibility.Visible;
            }
        }
        else if (isOpti)
        {
            var route = tag.Substring(5);
            var alreadyActive = optiInstalled && detail?.Install?.FrameGen == true
                && string.Equals(detail.Install.FrameGenRoute, route, StringComparison.Ordinal);
            var mfgDirty = OptiMfgChanged();
            if (NeedsFgAddonReinstall())
            {
                var addonLabel = route == "anr" ? "ANR (Apex Neural Rendering FG)" : "Helix FG";
                OptiFgHintText.Text = $"{addonLabel} requiere descargar el paquete adicional y reinstalar OptiScaler (se conserva tu calidad actual). Pulsa el botón para hacerlo automáticamente en un clic.";
                ApplyOptiFgButton.Content = $"Instalar OptiScaler + {(route == "anr" ? "ANR" : "Helix FG")} automáticamente";
                ApplyOptiFgButton.Visibility = Visibility.Visible;
            }
            else if (alreadyActive && !mfgDirty)
            {
                OptiFgHintText.Text = route == "anr"
                    ? "✓ ANR activo: en el menú del juego elige DLSS y activa Generación de fotogramas."
                    : route == "optiscaler"
                        ? "✓ OptiFG activo: genera fotogramas desde OptiScaler (pulsa Insert en el juego para ajustar)."
                        : "✓ Esta ruta de Generación de frames ya está activa en OptiScaler.";
                ApplyOptiFgButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                OptiFgHintText.Text = optiInstalled
                    ? (mfgDirty && alreadyActive
                        ? "Pulsa Aplicar para guardar el nuevo multiplicador de fotogramas (MFG) en OptiScaler.ini."
                        : "Pulsa Aplicar para activar esta ruta de Generación de frames en el OptiScaler instalado (sin reinstalar).")
                    : "Esta ruta de Generación de frames se activará automáticamente al instalar OptiScaler.";
                ApplyOptiFgButton.Content = mfgDirty && alreadyActive
                    ? "Guardar multiplicador MFG en OptiScaler"
                    : "Aplicar Generación de frames en OptiScaler";
                ApplyOptiFgButton.Visibility = optiInstalled ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        LsfgMakoFgPanel.Visibility = isLsfg ? Visibility.Visible : Visibility.Collapsed;
        LsfgTypePanel.Visibility = Visibility.Visible;

        var adaptive = LsfgModeComboBox.SelectedIndex == 1;
        LsfgFixedPanel.Visibility = adaptive ? Visibility.Collapsed : Visibility.Visible;
        LsfgAdaptivePanel.Visibility = adaptive ? Visibility.Visible : Visibility.Collapsed;
        LsfgFlowManualPanel.Visibility = LsfgFlowPresetComboBox.SelectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LsfgCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loadingLsfgUi) return;
        UpdateUnifiedFgVisibility();
    }

    private void LsfgFlowPreset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loadingLsfgUi) return;
        var presetValue = LsfgFlowPresetComboBox.SelectedIndex switch
        {
            0 => 100,
            1 => 75,
            2 => 50,
            3 => 25,
            _ => (int)LsfgFlowSlider.Value,
        };
        LsfgFlowSlider.Value = presetValue;
        LsfgFlowValueText.Text = $"{presetValue}%";
        UpdateUnifiedFgVisibility();
    }

    private void LsfgSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (LsfgTargetFpsText is not null) LsfgTargetFpsText.Text = $"{(int)Math.Round(LsfgTargetFpsSlider.Value)} FPS";
        if (LsfgFlowValueText is not null) LsfgFlowValueText.Text = $"{(int)Math.Round(LsfgFlowSlider.Value)}%";
        if (MakoScaleFactorText is not null) MakoScaleFactorText.Text = $"{MakoScaleFactorSlider.Value:0.0}×";
        if (MakoSharpnessText is not null) MakoSharpnessText.Text = $"{(int)Math.Round(MakoSharpnessSlider.Value)}%";
    }

    private void ConfigureLosslessButton_Click(object sender, RoutedEventArgs e)
    {
        var ok = runtime.Lossless.ConfigureRecommendedDefaults(out var msg);
        ShowAppDialog("Configurar Lossless Scaling", msg, isSuccess: ok);
    }

    private void DisableLosslessButton_Click(object sender, RoutedEventArgs e)
    {
        var ok = runtime.Lossless.DisableWindowsStartup(out var msg);
        ShowAppDialog("Desactivar Lossless Scaling", msg, isSuccess: ok);
    }

    private async void AppVersionButton_Click(object sender, RoutedEventArgs e)
    {
        await CheckAndAutoUpdateAsync(manual: true);
    }

    private async Task CheckAndAutoUpdateAsync(bool manual = false)
    {
        try
        {
            if (manual)
            {
                UpdateBannerBorder.Visibility = Visibility.Visible;
                UpdateBannerText.Text = "Comprobando actualizaciones en GitHub...";
            }

            var current = typeof(MainWindow).Assembly.GetName().Version ?? new Version(1, 0, 5);
            var update = await runtime.Updater.CheckForUpdateAsync(current);
            if (update is null)
            {
                if (manual)
                {
                    UpdateBannerText.Text = $"✓ Ya tienes la última versión (v{current.Major}.{current.Minor}.{Math.Max(0, current.Build)}).";
                    await Task.Delay(3000);
                    UpdateBannerBorder.Visibility = Visibility.Collapsed;
                }
                return;
            }

            UpdateBannerBorder.Visibility = Visibility.Visible;
            UpdateBannerText.Text = $"Nueva versión {update.TagName} encontrada. Descargando actualización automáticamente...";

            var progress = new Progress<string>(status => UpdateBannerText.Text = status);
            var applied = await runtime.Updater.DownloadAndApplyUpdateAsync(update, progress);
            if (applied)
            {
                await Task.Delay(500);
                System.Windows.Application.Current.Shutdown();
            }
            else
            {
                UpdateBannerText.Text = $"Nueva versión {update.TagName} disponible en GitHub (no se pudo aplicar automáticamente).";
            }
        }
        catch (Exception ex)
        {
            if (manual)
            {
                UpdateBannerBorder.Visibility = Visibility.Visible;
                UpdateBannerText.Text = $"No se pudo comprobar actualizaciones: {ex.Message}";
            }
        }
    }

    private void ShowAppDialog(string title, string body, bool isSuccess)
    {
        AppDialogTitleText.Text = title;
        AppDialogBodyText.Text = body;
        AppDialogIconText.Text = isSuccess ? "✓" : "!";
        AppDialogIconText.Foreground = (System.Windows.Media.Brush)FindResource(isSuccess ? "SuccessBrush" : "WarnBrush");
        AppDialogIconBadge.BorderBrush = (System.Windows.Media.Brush)FindResource(isSuccess ? "SuccessBrush" : "WarnBrush");
        AppDialogIconBadge.Background = new SolidColorBrush(isSuccess
            ? System.Windows.Media.Color.FromRgb(17, 45, 30)
            : System.Windows.Media.Color.FromRgb(51, 36, 12));
        AppDialogOverlay.Visibility = Visibility.Visible;
        AppDialogOkButton.Focus();
    }

    private void AppDialogOkButton_Click(object sender, RoutedEventArgs e) =>
        AppDialogOverlay.Visibility = Visibility.Collapsed;

    private void AppDialogBackdrop_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        AppDialogOverlay.Visibility = Visibility.Collapsed;

    private void AppDialogCard_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
        e.Handled = true;

    private void LaunchLosslessButton_Click(object sender, RoutedEventArgs e)
    {
        if (!runtime.Lossless.LaunchLosslessScaling())
        {
            OpenExternalUri(new Uri($"steam://store/{LosslessScalingService.LosslessAppId}"));
        }
    }

    private void SaveLsfgMakoButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedAppId is not { } appId || detail is null) return;
        var tag = CurrentUnifiedFgTag();
        var profile = runtime.Lossless.GetProfile(appId);

        profile.LsfgEnabled = CurrentUnifiedFgTag() == "lsfg";
        profile.LsfgType = LsfgTypeComboBox.SelectedItem as string ?? "LSFG 3.0";
        profile.Mode = LsfgModeComboBox.SelectedIndex == 1 ? "adaptive" : "fixed";
        profile.Multiplier = Math.Clamp(LsfgMultiplierComboBox.SelectedIndex + 2, 2, 6);
        profile.TargetFps = (int)Math.Round(LsfgTargetFpsSlider.Value);
        profile.FlowPreset = LsfgFlowPresetComboBox.SelectedIndex switch
        {
            0 => "quality",
            1 => "balanced",
            2 => "performance",
            3 => "fastest",
            _ => "manual",
        };
        profile.FlowScale = Math.Round(LsfgFlowSlider.Value) / 100.0;
        profile.PerformanceMode = LsfgPerformanceCheckBox.IsChecked == true;
        profile.HdrSupport = LsfgHdrCheckBox.IsChecked == true;
        profile.AutoScale = LsfgAutoScaleCheckBox.IsChecked == true;

        var steamApp = runtime.FindSteamGame(appId);
        var synced = runtime.Lossless.SaveAndSyncProfile(appId, detail.Game.Name, detail.Exe, steamApp?.Root, profile, out var msg);
        LsfgSaveStatusText.Text = msg ?? "Guardado.";
        LsfgSaveStatusText.Foreground = (System.Windows.Media.Brush)FindResource(synced ? "SuccessBrush" : "AccentBrush");
        LsfgSaveStatusText.Visibility = Visibility.Visible;
        RenderGamesList();
    }

    private void MakoSpatialActivateButton_Click(object sender, RoutedEventArgs e) => SaveMakoSpatial(enable: true);
    private void MakoSpatialDeactivateButton_Click(object sender, RoutedEventArgs e) => SaveMakoSpatial(enable: false);

    private void SaveMakoSpatial(bool enable)
    {
        if (selectedAppId is not { } appId || detail is null) return;
        var profile = runtime.Lossless.GetProfile(appId);
        profile.MakoSpatialEnabled = enable;
        profile.ScalingType = MakoScalingTypeComboBox.SelectedItem as string ?? "LS1";
        profile.ScalingFactor = Math.Round(MakoScaleFactorSlider.Value, 2);
        profile.ScalingSharpness = Math.Round(MakoSharpnessSlider.Value) / 100.0;

        var steamApp = runtime.FindSteamGame(appId);
        var synced = runtime.Lossless.SaveAndSyncProfile(appId, detail.Game.Name, detail.Exe, steamApp?.Root, profile, out var msg);

        MakoSpatialDeactivateButton.Visibility = enable ? Visibility.Visible : Visibility.Collapsed;
        MakoSpatialActivateButton.Content = enable ? "Guardar cambios de Mako" : "Activar Mako (Escalado Espacial)";
        MakoSpatialStatusText.Text = enable ? (msg ?? "✓ Mako activado.") : "✓ Escalado espacial Mako desactivado.";
        MakoSpatialStatusText.Foreground = (System.Windows.Media.Brush)FindResource(synced || !enable ? "SuccessBrush" : "AccentBrush");
        MakoSpatialStatusText.Visibility = Visibility.Visible;
        RenderStatusCard();
        RenderGamesList();
    }

    // ---- Live Tools & Screenshot Comparison ----

    private async void SendInsertButton_Click(object sender, RoutedEventArgs e)
    {
        SendInsertButton.IsEnabled = false;
        LiveToolsStatusText.Text = "Cambia al juego... enviando tecla Insert en 3 segundos.";
        LiveToolsStatusText.Visibility = Visibility.Visible;
        await Task.Delay(3000);
        await Task.Run(LiveToolsService.SendInsertKey);
        LiveToolsStatusText.Text = "✓ Tecla Insert enviada.";
        SendInsertButton.IsEnabled = true;
    }

    private async void CaptureFrameButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedAppId is not { } appId) return;
        CaptureFrameButton.IsEnabled = false;
        LiveToolsStatusText.Text = "Capturando pantalla en 3 segundos...";
        LiveToolsStatusText.Visibility = Visibility.Visible;
        await Task.Delay(3000);

        try
        {
            var file = await Task.Run(() =>
            {
                var bounds = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
                using var bmp = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using var g = Graphics.FromImage(bmp);
                g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
                var path = Path.Combine(LiveToolsService.CapturesFolder(appId), $"capture_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                bmp.Save(path, ImageFormat.Png);
                return path;
            });
            LiveToolsStatusText.Text = $"✓ Captura guardada: {Path.GetFileName(file)}";
        }
        catch (Exception ex)
        {
            LiveToolsStatusText.Text = $"Error al capturar: {ex.Message}";
        }
        finally
        {
            CaptureFrameButton.IsEnabled = true;
        }
    }

    private void CompareCapturesButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedAppId is not { } appId) return;
        var files = LiveToolsService.ListCaptures(appId);
        if (files.Count == 0)
        {
            LiveToolsStatusText.Text = "Aún no hay capturas para este juego. Usa 'Capturar' primero.";
            LiveToolsStatusText.Visibility = Visibility.Visible;
            return;
        }

        var win = new Window
        {
            Title = $"Comparativa de capturas — {detail?.Game.Name ?? appId}",
            Width = 1040,
            Height = 620,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (System.Windows.Media.Brush)FindResource("BgPrimaryBrush"),
        };

        var grid = new Grid { Margin = new Thickness(12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var leftCombo = new System.Windows.Controls.ComboBox { ItemsSource = files.Select(Path.GetFileName).ToList(), SelectedIndex = files.Count > 1 ? 1 : 0, Margin = new Thickness(0, 0, 0, 8) };
        var rightCombo = new System.Windows.Controls.ComboBox { ItemsSource = files.Select(Path.GetFileName).ToList(), SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 8) };
        var leftImg = new Image { Stretch = Stretch.Uniform };
        var rightImg = new Image { Stretch = Stretch.Uniform };

        static BitmapImage LoadFile(string path)
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(path);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        void RefreshImages()
        {
            if (leftCombo.SelectedIndex >= 0 && leftCombo.SelectedIndex < files.Count) leftImg.Source = LoadFile(files[leftCombo.SelectedIndex]);
            if (rightCombo.SelectedIndex >= 0 && rightCombo.SelectedIndex < files.Count) rightImg.Source = LoadFile(files[rightCombo.SelectedIndex]);
        }

        leftCombo.SelectionChanged += (_, _) => RefreshImages();
        rightCombo.SelectionChanged += (_, _) => RefreshImages();
        RefreshImages();

        Grid.SetColumn(leftCombo, 0);
        Grid.SetColumn(rightCombo, 2);
        Grid.SetRow(leftImg, 1); Grid.SetColumn(leftImg, 0);
        Grid.SetRow(rightImg, 1); Grid.SetColumn(rightImg, 2);

        grid.Children.Add(leftCombo);
        grid.Children.Add(rightCombo);
        grid.Children.Add(leftImg);
        grid.Children.Add(rightImg);
        win.Content = grid;
        win.ShowDialog();
    }

    // ---- Bulk Actions Modal ----

    private void BulkButton_Click(object sender, RoutedEventArgs e)
    {
        if (jobRunning || games.Length == 0) return;

        var win = new Window
        {
            Title = "Gestionar varios juegos — Escaladores",
            Width = 560,
            Height = 560,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (System.Windows.Media.Brush)FindResource("BgPrimaryBrush"),
        };

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var modeCombo = new System.Windows.Controls.ComboBox
        {
            ItemsSource = new[]
            {
                "Instalar escalador recomendado en juegos sin instalar",
                "Desinstalar escalador en juegos instalados",
            },
            SelectedIndex = 0,
            Margin = new Thickness(0, 0, 0, 10),
        };
        root.Children.Add(modeCombo);

        var selectBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var selectAllBtn = new Button { Content = "Marcar todos", Style = (Style)FindResource("SecondaryButtonStyle"), Margin = new Thickness(0, 0, 8, 0) };
        var selectNoneBtn = new Button { Content = "Desmarcar todos", Style = (Style)FindResource("SecondaryButtonStyle") };
        selectBar.Children.Add(selectAllBtn);
        selectBar.Children.Add(selectNoneBtn);
        Grid.SetRow(selectBar, 1);
        root.Children.Add(selectBar);

        var listStack = new StackPanel();
        var scroll = new ScrollViewer { Content = listStack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);

        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var statusTxt = new TextBlock { Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush"), Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
        var bar = new System.Windows.Controls.ProgressBar { Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 8) };
        var runBtn = new Button { Content = "Ejecutar lote", Style = (Style)FindResource("PrimaryButtonStyle"), HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch };
        footer.Children.Add(statusTxt);
        footer.Children.Add(bar);
        footer.Children.Add(runBtn);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        var boxes = new List<(CheckBox Box, UpscalerGameSummary Game)>();

        void Populate()
        {
            listStack.Children.Clear();
            boxes.Clear();
            var uninstallMode = modeCombo.SelectedIndex == 1;
            var targets = uninstallMode
                ? games.Where(g => g.State is UpscalerGameStates.Installed or UpscalerGameStates.Missing or UpscalerGameStates.PanelUnknown).ToList()
                : games.Where(g => g.State == UpscalerGameStates.None && g.Running != true && !g.Updating).ToList();

            foreach (var g in targets)
            {
                var cb = new CheckBox { Content = $"{g.Name} ({g.AppId})", IsChecked = true, Margin = new Thickness(4, 4, 4, 4) };
                boxes.Add((cb, g));
                listStack.Children.Add(cb);
            }

            statusTxt.Text = targets.Count == 0
                ? "No hay juegos elegibles para esta acción."
                : $"{targets.Count} juegos elegibles.";
            runBtn.IsEnabled = targets.Count > 0;
        }

        modeCombo.SelectionChanged += (_, _) => Populate();
        selectAllBtn.Click += (_, _) => { foreach (var (b, _) in boxes) b.IsChecked = true; };
        selectNoneBtn.Click += (_, _) => { foreach (var (b, _) in boxes) b.IsChecked = false; };
        Populate();

        runBtn.Click += async (_, _) =>
        {
            var selected = boxes.Where(x => x.Box.IsChecked == true).Select(x => x.Game).ToList();
            if (selected.Count == 0) return;

            var uninstallMode = modeCombo.SelectedIndex == 1;
            runBtn.IsEnabled = false;
            modeCombo.IsEnabled = false;
            bar.Visibility = Visibility.Visible;
            bar.Maximum = selected.Count;
            bar.Value = 0;

            var done = 0;
            var skipped = 0;
            for (var i = 0; i < selected.Count; i++)
            {
                var g = selected[i];
                statusTxt.Text = $"({i + 1}/{selected.Count}) Procesando {g.Name}...";
                try
                {
                    UpscalersResponse resp;
                    if (uninstallMode)
                    {
                        resp = await runtime.SendAsync(UpscalersRequest.Uninstall(g.AppId, Experimental));
                    }
                    else
                    {
                        var gResp = await runtime.SendAsync(UpscalersRequest.Game(g.AppId));
                        if (gResp.Status != UpscalersResponseStatus.Ok || gResp.Game is not { } gd || gd.AntiCheat || gd.Recipe is { Installable: false })
                        {
                            skipped++;
                            bar.Value = i + 1;
                            continue;
                        }
                        var t = TestedDefaults.For(gd, gpuFamily);
                        var build = TestedDefaults.OpenBuild(gd, null, t) ?? gd.Preferred ?? gd.Builds.FirstOrDefault()?.Id;
                        if (string.IsNullOrEmpty(build))
                        {
                            skipped++;
                            bar.Value = i + 1;
                            continue;
                        }
                        var model = gd.Builds.FirstOrDefault(b => b.Id == build)?.Models.FirstOrDefault();
                        resp = await runtime.SendAsync(gd.InstallRequest(build, DefaultQuality, model, Experimental, false, null));
                    }

                    if (resp.Status == UpscalersResponseStatus.Ok && resp.Job is { } job)
                    {
                        while (true)
                        {
                            await Task.Delay(500);
                            var jResp = await runtime.SendAsync(UpscalersRequest.Job());
                            if (jResp.Job is null || jResp.Job.State != UpscalerJobStates.Running)
                            {
                                if (jResp.Job?.State == UpscalerJobStates.Done) done++;
                                else skipped++;
                                break;
                            }
                        }
                    }
                    else
                    {
                        skipped++;
                    }
                }
                catch
                {
                    skipped++;
                }

                bar.Value = i + 1;
            }

            statusTxt.Text = $"Finalizado: {done} completados, {skipped} omitidos.";
            modeCombo.IsEnabled = true;
            runBtn.IsEnabled = true;
            await LoadOverviewAsync(reloadGame: true);
        };

        win.Content = root;
        win.ShowDialog();
    }
}
