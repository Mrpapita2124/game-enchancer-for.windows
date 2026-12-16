using System.Windows;
using System.Windows.Controls;
using PanelDeControl.Core.Upscalers;

namespace Escaladores.App;

public partial class MainWindow
{
    private UpscalerImageSettings? image;
    private UpscalerIniSection[]? iniSchema;
    private string? selectedRoute;
    private (bool On, double Value)? loadedSharpness;
    private string? loadedInt8;
    private string loadedOptiMfg = "auto";
    private string selectedOptiMfg = "auto";
    private bool frameGenOn;
    private bool settingsBusy;

    private bool OptiScalerInstalled => detail?.Install is { Engine: "optiscaler", Status: UpscalerGameStates.Installed };

    private bool ChoosingAddonBeforeInstall() =>
        detail is { Install: null, FgAddonBuild: not null, FgAddonRoutes: { Length: > 0 } }
        && detail.Builds.FirstOrDefault(build => build.Id == selectedBuild) is { Engine: null or "optiscaler" };

    private async Task LoadSettingsAsync(string appId, long generation)
    {
        var installed = detail?.Install;
        frameGenOn = installed?.FrameGen == true;
        selectedRoute = installed?.FrameGenRoute;
        image = null;
        iniSchema = null;
        RenderSettings();
        RenderUnifiedFrameGenAndMako();

        var response = await runtime.SendAsync(UpscalersRequest.Image(appId));
        if (generation != selectionGeneration || appId != selectedAppId) return;

        ShowImage(response.Status == UpscalersResponseStatus.Ok ? response.Image : null);
        RenderSettings();
        if (OptiScalerInstalled)
        {
            await LoadIniAsync();
        }
    }

    private void ShowImage(UpscalerImageSettings? settings)
    {
        image = settings;
        loadedSharpness = null;
        if (settings?.Sharpness is { } sharpness)
        {
            SharpnessCheckBox.IsChecked = sharpness.Enabled == true;
            SharpnessSlider.Value = Math.Round((sharpness.Value ?? 0) * 100);
            SharpnessValueText.Text = $"{(int)SharpnessSlider.Value}%";
            loadedSharpness = (SharpnessCheckBox.IsChecked == true, SharpnessSlider.Value);
        }

        Int8ComboBox.SelectedItem = settings?.Int8;
        loadedInt8 = Int8ComboBox.SelectedItem as string;
    }

    private async Task LoadIniAsync()
    {
        var appId = selectedAppId;
        if (appId is null || !OptiScalerInstalled || iniSchema is not null)
        {
            RenderSettings();
            return;
        }

        var generation = selectionGeneration;
        var response = await runtime.SendAsync(UpscalersRequest.Ini(appId));
        if (generation != selectionGeneration || appId != selectedAppId) return;

        iniSchema = response.Status == UpscalersResponseStatus.Ok ? response.Ini : null;
        SyncOptiMfgFromIni();
        RenderSettings();
        UpdateUnifiedFgVisibility();
    }

    private void RenderSettings()
    {
        var install = detail?.Install;
        var configurable = install is { Status: UpscalerGameStates.Installed, Engine: "optiscaler" or "helixsr" } && !loadingGame && !spatialMode;
        var idle = !settingsBusy && !jobRunning;

        var qualityChanged = configurable && ChosenQuality(install!) != install!.Quality;
        ApplyQualityButton.Visibility = qualityChanged ? Visibility.Visible : Visibility.Collapsed;
        ApplyQualityButton.IsEnabled = idle && qualityChanged;

        var needsAddonReinstall = NeedsFgAddonReinstall();
        var mfgChanged = OptiMfgChanged();
        var isXeFg = CurrentUnifiedFgTag().StartsWith("xefg:", StringComparison.Ordinal);
        ApplyOptiFgButton.IsEnabled = idle && configurable && (isXeFg || needsAddonReinstall || SettingsChanged(install!) || mfgChanged);

        ImageCard.Visibility = !spatialMode && image?.Supported == true ? Visibility.Visible : Visibility.Collapsed;
        var hasSharpness = image?.Sharpness is not null;
        SharpnessCheckBox.Visibility = hasSharpness ? Visibility.Visible : Visibility.Collapsed;
        SharpnessRow.Visibility = hasSharpness ? Visibility.Visible : Visibility.Collapsed;

        var hasInt8 = image?.Int8 is not null;
        Int8LabelText.Visibility = hasInt8 ? Visibility.Visible : Visibility.Collapsed;
        Int8ComboBox.Visibility = hasInt8 ? Visibility.Visible : Visibility.Collapsed;

        ImageApplyButton.IsEnabled = idle;
        ImageRestoreButton.Visibility = image?.Managed == true ? Visibility.Visible : Visibility.Collapsed;
        ImageRestoreButton.IsEnabled = idle;

        IniPanel.Visibility = OptiScalerInstalled && iniSchema is not null ? Visibility.Visible : Visibility.Collapsed;
        IniSaveButton.IsEnabled = idle;

        if (settingsBusy) ActionButton.IsEnabled = false;
    }

    private string? ChosenQuality(UpscalerInstallEntry install) =>
        useGameQuality ? null : (selectedQuality.Length == 0 ? install.Quality : selectedQuality);

    private bool SettingsChanged(UpscalerInstallEntry install) =>
        install.Engine == "optiscaler"
            ? ChosenQuality(install) != install.Quality || frameGenOn != (install.FrameGen == true) || (frameGenOn && selectedRoute != install.FrameGenRoute)
            : ChosenQuality(install) != install.Quality;

    private void SharpnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SharpnessValueText is not null)
        {
            SharpnessValueText.Text = $"{(int)Math.Round(e.NewValue)}%";
        }
    }

    private async void ApplySettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (detail?.Install is not { } install || selectedAppId is not { } appId || settingsBusy) return;

        // If the user picked XeFG / MFG (Intel XeSS 3 DLLs: libxess_fg.dll + libxell.dll),
        // download/cache them automatically and configure OptiScaler.ini for real x2/x3/x4 MFG on AMD/Intel/NVIDIA!
        var fgTag = CurrentUnifiedFgTag();
        if (fgTag.StartsWith("xefg:", StringComparison.Ordinal))
        {
            await ApplyXeFgMfgAsync(appId, fromGameMenu: fgTag == "xefg:game");
            return;
        }

        // If the user picked ANR or Helix FG on an already-installed OptiScaler that lacks that addon,
        // automatically uninstall and reinstall with the addon in one click!
        if (NeedsFgAddonReinstall() && selectedRoute is { } addonRoute)
        {
            await ReinstallWithFgAddonAsync(appId, addonRoute);
            return;
        }

        settingsBusy = true;
        RenderSettings();
        var didConfigure = SettingsChanged(install);
        UpscalersResponse? response = null;
        if (didConfigure)
        {
            response = await runtime.SendAsync(UpscalersRequest.Configure(
                appId,
                ChosenQuality(install),
                install.Sharpness,
                install.Engine == "optiscaler" && frameGenOn,
                frameGenOn ? selectedRoute : install.FrameGenRoute,
                install.Model,
                Experimental));
        }

        var mfgApplied = false;
        if (install.Engine == "optiscaler" && frameGenOn && OptiMfgChanged()
            && (response is null || response.Status == UpscalersResponseStatus.Ok))
        {
            mfgApplied = await ApplyOptiMfgIniAsync(appId, selectedOptiMfg);
        }

        settingsBusy = false;
        UpdateActionState();
        if (appId != selectedAppId) return;

        if (response is not null)
        {
            if (response.Status == UpscalersResponseStatus.Ok && response.Options is { } options)
            {
                install.Quality = options.Quality;
                useGameQuality = options.Quality is null;
                selectedQuality = options.Quality is { } saved && Qualities.Contains(saved) ? saved : string.Empty;
                if (selectedQuality.Length > 0) lastPanelQuality = selectedQuality;
                install.FrameGen = options.FrameGen == "on" ? true : null;
                install.FrameGenRoute = options.FrameGenRoute;
                ShowResult(Localization.Get(options.Live == false ? "UpscalersAppliedNextLaunch" : "UpscalersApplied"), true);
            }
            else
            {
                ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
            }
        }
        else if (mfgApplied)
        {
            ShowResult(Localization.Get("UpscalersApplied"), true);
        }

        RenderSettings();
        UpdateUnifiedFgVisibility();
    }

    private async void ImageApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedAppId is not { } appId || image is null || settingsBusy) return;

        settingsBusy = true;
        RenderSettings();
        var sharpOn = SharpnessCheckBox.IsChecked == true;
        var sharpnessChanged = image.Sharpness is not null && loadedSharpness != (sharpOn, SharpnessSlider.Value);
        var value = Math.Round(SharpnessSlider.Value) / 100.0;
        var int8 = image.Int8 is not null && Int8ComboBox.SelectedItem is string chosen && chosen != loadedInt8 ? chosen : null;
        if (!sharpnessChanged && int8 is null)
        {
            settingsBusy = false;
            UpdateActionState();
            RenderSettings();
            return;
        }

        var response = await runtime.SendAsync(UpscalersRequest.SetImage(
            appId,
            sharpnessChanged ? sharpOn : null,
            sharpnessChanged ? value : null,
            int8,
            Experimental));
        await FinishImageAsync(appId, response);
    }

    private async void ImageRestoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedAppId is not { } appId || settingsBusy) return;
        settingsBusy = true;
        RenderSettings();
        var response = await runtime.SendAsync(UpscalersRequest.RestoreImage(appId, Experimental));
        await FinishImageAsync(appId, response);
    }

    private Task FinishImageAsync(string appId, UpscalersResponse response)
    {
        settingsBusy = false;
        UpdateActionState();
        if (appId != selectedAppId) return Task.CompletedTask;

        if (response.Status == UpscalersResponseStatus.Ok && response.Image is { } updated)
        {
            ShowImage(updated);
            iniSchema = null;
            ShowResult(Localization.Get("UpscalersApplied"), true);
        }
        else
        {
            ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
        }

        RenderSettings();
        return advancedOpen ? LoadIniAsync() : Task.CompletedTask;
    }

    private void IniKeyTextBox_TextChanged(object sender, TextChangedEventArgs e) => RenderIniHint();

    private void RenderIniHint()
    {
        var typed = IniKeyTextBox.Text.Trim();
        var dot = typed.IndexOf('.');
        var match = iniSchema?
            .Where(section => dot < 0 || string.Equals(section.Name, typed.Substring(0, dot), StringComparison.Ordinal))
            .SelectMany(section => section.Keys.Select(key => (Section: section.Name, Key: key)))
            .Where(entry => string.Equals(entry.Key.Key, dot < 0 ? typed : typed.Substring(dot + 1), StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (match is not { Count: 1 })
        {
            IniHintText.Text = string.Empty;
            IniHintText.Visibility = Visibility.Collapsed;
            return;
        }

        var (section, key) = match[0];
        var parts = new[]
        {
            $"{section}.{key.Key} = {key.Value}" + (key.Managed ? "  ·  " + Localization.Get("UpscalersIniManaged") : string.Empty),
            key.Choices is { Length: > 0 } ? string.Join(", ", key.Choices) : null,
            key.Help.FirstOrDefault(),
        };
        IniHintText.Text = string.Join("\n", parts.Where(p => !string.IsNullOrEmpty(p)));
        IniHintText.Visibility = Visibility.Visible;
    }

    private async void IniSaveButton_Click(object sender, RoutedEventArgs e)
    {
        var key = IniKeyTextBox.Text.Trim();
        var value = IniValueTextBox.Text.Trim();
        if (selectedAppId is not { } appId || settingsBusy || key.Length == 0 || value.Length == 0) return;

        settingsBusy = true;
        RenderSettings();
        var response = await runtime.SendAsync(UpscalersRequest.SetIni(appId, key, value, Experimental));
        settingsBusy = false;
        UpdateActionState();
        if (appId != selectedAppId) return;

        if (response.Status == UpscalersResponseStatus.Ok && response.IniEdit is { } edit)
        {
            ShowResult($"{Localization.Get("UpscalersIniSaved")}: {edit.Key} = {edit.Value}", true);
            iniSchema = null;
            await LoadIniAsync();
            RenderIniHint();
        }
        else
        {
            ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
            RenderSettings();
        }
    }
}
