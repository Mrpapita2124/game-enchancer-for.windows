using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using PanelDeControl.Core.Upscalers;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;

namespace Escaladores.App;

public partial class MainWindow
{
    private const string EngineMako = "mako";
    private bool gameBusy;
    private bool useGameQuality;
    private bool updatingUseGameQuality;
    private string lastPanelQuality = DefaultQuality;

    private sealed class BuildOption
    {
        public BuildOption(UpscalerBuildEntry build, string? model, string label, string? note, bool tested = false)
        {
            Build = build;
            Model = model;
            Label = label;
            Note = note;
            Tested = tested;
        }

        public UpscalerBuildEntry Build { get; }
        public string? Model { get; }
        public string Label { get; }
        public string? Note { get; }
        public bool Tested { get; }
    }

    private async void GameRowButton_Click(object sender, RoutedEventArgs e)
    {
        if (jobRunning || sender is not Button { Tag: string appId }) return;
        if (selectedAppId == appId && detail is not null) return;

        selectedAppId = appId;
        selectionGeneration++;
        ClearModAttempt();
        detail = null;
        selectedBuild = null;
        selectedModel = null;
        selectedQuality = DefaultQuality;
        lastPanelQuality = DefaultQuality;
        useGameQuality = false;
        modelDropdownOpen = false;
        spatialMode = runtime.Lossless.GetProfile(appId).MakoSpatialEnabled;
        AntiCheatCheckBox.IsChecked = false;
        ShowResult(string.Empty, true);
        RenderGamesList();

        EmptyStatePanel.Visibility = Visibility.Collapsed;
        DetailScrollViewer.Visibility = Visibility.Visible;
        DetailScrollViewer.ScrollToTop();

        var summary = games.FirstOrDefault(g => g.AppId == appId);
        DetailTitleText.Text = summary?.Name ?? appId;
        DetailSubtitleText.Text = $"Steam AppID: {appId}";
        DetailCoverImage.Source = null;
        _ = LoadCoverIntoAsync(DetailCoverImage, appId);

        await LoadGameAsync();
    }

    private async Task LoadGameAsync()
    {
        if (selectedAppId is not { } appId) return;

        var generation = selectionGeneration;
        loadingGame = true;
        RenderDetailView();

        var response = await runtime.SendAsync(UpscalersRequest.Game(appId));
        if (generation != selectionGeneration || appId != selectedAppId) return;

        loadingGame = false;
        if (response.Status != UpscalersResponseStatus.Ok || response.Game is null)
        {
            detail = null;
            ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
            RenderDetailView();
            return;
        }

        detail = response.Game;
        var summaryRow = games.FirstOrDefault(g => g.AppId == detail.Game.AppId);
        if (summaryRow is not null && summaryRow.Inputs is null && detail.Game.Inputs is { Length: > 0 })
        {
            summaryRow.Inputs = detail.Game.Inputs;
            RenderGamesList();
        }
        var installed = detail.Install;
        tested = TestedDefaults.For(detail, gpuFamily);
        selectedBuild = TestedDefaults.OpenBuild(detail, selectedBuild, tested);
        var models = detail.Builds.FirstOrDefault(entry => entry.Id == selectedBuild)?.Models ?? Array.Empty<string>();
        selectedModel = installed?.Build == selectedBuild && installed?.Model is { } model && models.Contains(model)
            ? model
            : selectedModel is not null && models.Contains(selectedModel)
                ? selectedModel
                : tested?.Build == selectedBuild && tested?.Model is { } testedModel && models.Contains(testedModel)
                    ? testedModel
                    : models.FirstOrDefault();

        if (installed is not null)
        {
            spatialMode = false;
            if (installed.Quality is { } q && Qualities.Contains(q))
            {
                useGameQuality = false;
                selectedQuality = q;
                lastPanelQuality = q;
            }
            else
            {
                useGameQuality = installed.Engine == "optiscaler" && installed.Quality is null;
                selectedQuality = string.Empty;
            }
        }
        else
        {
            useGameQuality = false;
            if (selectedQuality.Length == 0) selectedQuality = DefaultQuality;
            lastPanelQuality = selectedQuality;
            spatialMode = runtime.Lossless.GetProfile(appId).MakoSpatialEnabled;
        }

        RenderDetailView();
        await LoadSettingsAsync(appId, generation);
        RefreshSuggestions(appId);
    }

    private void RenderDetailView()
    {
        if (selectedAppId is null)
        {
            EmptyStatePanel.Visibility = Visibility.Visible;
            DetailScrollViewer.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyStatePanel.Visibility = Visibility.Collapsed;
        DetailScrollViewer.Visibility = Visibility.Visible;

        var summary = detail?.Game ?? games.FirstOrDefault(g => g.AppId == selectedAppId);
        DetailTitleText.Text = summary?.Name ?? selectedAppId;
        var sub = ComputeDetailSubtitle(summary);
        DetailSubtitleText.Text = string.IsNullOrEmpty(sub) ? $"Steam AppID: {selectedAppId}" : $"{sub} · AppID {selectedAppId}";

        RenderStatusCard();
        RenderBuilds(refreshEngines: true);
        RenderAdvancedSection();
        RenderEclipseCard();
        RenderWikiCard();
        RenderUnifiedFrameGenAndMako();
        UpdateActionState();
    }

    private string ComputeDetailSubtitle(UpscalerGameSummary? summary)
    {
        if (detail is null) return string.Empty;
        if (detail.Install is { Status: UpscalerGameStates.Installed } installed && !string.IsNullOrEmpty(installed.Label))
        {
            return installed.Label!;
        }
        if (detail.Foreign is not null || summary?.State == UpscalerGameStates.Foreign)
        {
            return Localization.Get("UpscalersStateForeign");
        }
        var uses = detail.Inputs.Select(input => input.Kind).Where(OwnInputs.Contains).Select(Localization.InputName).Distinct().ToArray();
        return uses.Length > 0 ? Localization.Format("UpscalersSubUses", string.Join(", ", uses)) : string.Empty;
    }

    private void RenderStatusCard()
    {
        var title = string.Empty;
        var sub = string.Empty;
        var icon = "○";
        var iconBrushKey = "TextMutedBrush";

        if (detail is null)
        {
            title = loadingGame ? Localization.Get("UpscalersLoading") : string.Empty;
        }
        else if (selectedAppId is not null && runtime.Lossless.GetProfile(selectedAppId).MakoSpatialEnabled && (spatialMode || detail.Install is null))
        {
            icon = "●";
            iconBrushKey = "AccentBrush";
            title = "Mako (Escalado Espacial) activo";
            sub = "Sincronizado con Lossless Scaling en Windows.";
        }
        else if (detail.Install is { } installed)
        {
            if (installed.Status == UpscalerGameStates.Missing)
            {
                icon = "⚠";
                iconBrushKey = "WarnBrush";
                title = Localization.Get("UpscalersStateMissing");
            }
            else
            {
                var name = !string.IsNullOrEmpty(installed.Label) ? DllLabel(installed.Build, installed.Label!) : null;
                if (installed.Verdict == "broken")
                {
                    icon = "⚠";
                    iconBrushKey = "DangerBrush";
                    title = Localization.Get("UpscalersStatusBroken");
                }
                else if (installed.Verdict == "active" && name is not null)
                {
                    icon = "●";
                    iconBrushKey = "SuccessBrush";
                    title = Localization.Format("UpscalersStateWorking", name);
                }
                else
                {
                    icon = installed.Verdict == "loaded" ? "⚠" : "◔";
                    iconBrushKey = installed.Verdict == "loaded" ? "WarnBrush" : "AccentBrush";
                    title = name is not null
                        ? Localization.Format("UpscalersStatusInstalled", name)
                        : Localization.Get(installed.Build.Length == 0 ? "UpscalersStateInstalledUnknown" : "UpscalersStateInstalled");
                }

                sub = installed.Verdict switch
                {
                    "active" => string.Empty,
                    "broken" => string.Empty,
                    "loaded" => Localization.Get("UpscalersStatusLoaded"),
                    _ => ResultText.Text.Length == 0 && installed.Build.Length != 0
                        ? Localization.Get(IsDll(installed.Build) ? "UpscalersDllCheck" : "UpscalersStatusPending")
                        : string.Empty,
                };
            }
        }
        else if (detail.Foreign is not null || detail.Game.State == UpscalerGameStates.Foreign)
        {
            icon = "⇄";
            iconBrushKey = "WarnBrush";
            title = Localization.Get("UpscalersForeignTitle");
            sub = Localization.Get("UpscalersErrForeign");
        }
        else
        {
            title = Localization.Get("UpscalersStatusNone");
        }

        StatusIconText.Text = icon;
        StatusIconText.Foreground = (System.Windows.Media.Brush)FindResource(iconBrushKey);
        StatusTitleText.Text = title;
        StatusSubText.Text = sub;
        StatusSubText.Visibility = string.IsNullOrEmpty(sub) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderAdvancedSection()
    {
        var exe = detail?.Exe;
        var apis = detail is null
            ? Array.Empty<string>()
            : detail.Apis.Where(api => !string.Equals(api, "dxgi", StringComparison.OrdinalIgnoreCase)).ToArray();

        AdvancedExeText.Text = string.IsNullOrEmpty(exe) ? string.Empty : Localization.Get("UpscalersExe") + ": " + exe;
        AdvancedExeText.Visibility = string.IsNullOrEmpty(AdvancedExeText.Text) ? Visibility.Collapsed : Visibility.Visible;

        AdvancedApisText.Text = apis.Length == 0 ? string.Empty : Localization.Get("UpscalersApis") + ": " + string.Join(", ", apis);
        AdvancedApisText.Visibility = string.IsNullOrEmpty(AdvancedApisText.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private List<BuildOption> BuildOptionsFor(string engine)
    {
        var options = new List<BuildOption>();
        if (detail is null || engine == EngineMako) return options;

        var builds = UpscalerEngines.BuildsOf(detail.Builds, engine);
        var shown = new List<UpscalerBuildEntry>();
        foreach (var build in builds.OrderByDescending(entry => entry.Supported))
        {
            if (!build.Supported)
            {
                if (gpuFamily.StartsWith("rdna", StringComparison.Ordinal))
                {
                    if (builds.Any(other => other.Supported && other.Family == build.Family && other.Version == build.Version)) continue;
                }
                else if (shown.Any(other => !other.Supported && other.Family == build.Family && other.Version == build.Version && other.Channel == build.Channel))
                {
                    continue;
                }
            }
            shown.Add(build);
        }

        foreach (var build in shown)
        {
            var name = Localization.FamilyName(build.Family) + " " + build.Version
                + (build.Channel == "beta" ? " " + Localization.Get("UpscalersBeta") : string.Empty);
            var note = new List<string>();
            if (build.Id == detail.Preferred) note.Add(Localization.Get("UpscalersRecommended"));
            if (!build.Supported) note.Add(Localization.Get("UpscalersUntested"));
            if (build.DownloadBytes > 0) note.Add(Localization.Format("UpscalersMegabytes", Localization.Megabytes(build.DownloadBytes)));
            var joined = note.Count > 0 ? string.Join(" · ", note) : null;

            if (build.Models.Length == 0)
            {
                options.Add(new BuildOption(build, null, name, joined, IsTested(build, null)));
                continue;
            }

            foreach (var model in build.Models)
            {
                var modelLabel = model == "full" ? Localization.Get("UpscalersModel_full") : model == "lite" ? "Lite" : model;
                options.Add(new BuildOption(build, model, $"{name} {modelLabel}", joined, IsTested(build, model)));
            }
        }

        var repeated = options.GroupBy(o => o.Label).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        return options
            .Select(o => repeated.Contains(o.Label) && o.Build.Id.Contains("rdna2", StringComparison.Ordinal)
                ? new BuildOption(o.Build, o.Model, o.Label + " · RDNA 2", o.Note, o.Tested)
                : o)
            .ToList();
    }

    private void RenderBuilds(bool refreshEngines = true)
    {
        BuildListPanel.Children.Clear();
        ModelPickerHost.Visibility = detail is not null ? Visibility.Visible : Visibility.Collapsed;
        if (detail is null) return;

        var engine = refreshEngines
            ? RenderEngines()
            : (EngineComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? (spatialMode ? EngineMako : UpscalerEngines.OptiScaler);

        var isMako = engine == EngineMako;
        ModelDisclosureButton.Visibility = isMako || detail.Install is not null ? Visibility.Collapsed : Visibility.Visible;
        ModelDropdownPanel.Visibility = !isMako && detail.Install is null && modelDropdownOpen ? Visibility.Visible : Visibility.Collapsed;
        ModelDisclosureChevron.Text = modelDropdownOpen ? "▴" : "▾";

        MakoSpatialCard.Visibility = isMako ? Visibility.Visible : Visibility.Collapsed;
        PrimaryActionArea.Visibility = isMako ? Visibility.Collapsed : Visibility.Visible;
        QualityCard.Visibility = !isMako && (detail.Install is null || detail.Install.Engine is "optiscaler" or "helixsr")
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (isMako || detail.Install is not null)
        {
            return;
        }

        var options = BuildOptionsFor(engine);
        var currentOption = options.FirstOrDefault(o => o.Build.Id == selectedBuild && o.Model == selectedModel)
            ?? options.FirstOrDefault();
        SelectedModelSummaryText.Text = currentOption is null
            ? "Seleccionar modelo..."
            : currentOption.Label + (currentOption.Tested ? " ★" : "") + (currentOption.Note is not null ? $"  ({currentOption.Note})" : "");

        foreach (var option in options)
        {
            var stack = new StackPanel();
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new TextBlock { Text = option.Label, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (option.Tested)
            {
                titleRow.Children.Add(new TextBlock
                {
                    Text = " ★",
                    Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush"),
                    ToolTip = Localization.Get("UpscalersTestedPackage"),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            stack.Children.Add(titleRow);

            if (option.Note is not null)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = option.Note,
                    FontSize = 11.5,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush"),
                    Margin = new Thickness(0, 2, 0, 0),
                });
            }

            var btn = new Button
            {
                Tag = option,
                Content = stack,
                Style = (Style)FindResource("OptionCardButtonStyle"),
                Margin = new Thickness(0, 0, 0, 5),
            };
            btn.Click += BuildChip_Click;
            BuildListPanel.Children.Add(btn);
        }
    }

    private string RenderEngines()
    {
        var engines = UpscalerEngines.Available(detail!.Builds).ToList();
        if (!engines.Contains(EngineMako))
        {
            engines.Add(EngineMako);
        }

        var current = spatialMode
            ? EngineMako
            : UpscalerEngines.Current(detail, selectedBuild) ?? UpscalerEngines.OptiScaler;

        renderingEngines = true;
        EngineComboBox.Items.Clear();
        foreach (var engine in engines)
        {
            var label = engine == EngineMako
                ? "🦈 Mako (Escalado Espacial vía Lossless Scaling)"
                : engine == UpscalerEngines.Dll ? "📄 " + Localization.EngineName(engine)
                : engine == UpscalerEngines.HelixSr ? "✨ HelixSR"
                : "🔷 OptiScaler";
            EngineComboBox.Items.Add(new ComboBoxItem { Content = label, Tag = engine });
        }
        EngineComboBox.SelectedIndex = Math.Max(0, engines.IndexOf(current));
        renderingEngines = false;
        return current;
    }

    private void ModelDisclosureButton_Click(object sender, RoutedEventArgs e)
    {
        if (jobRunning) return;
        modelDropdownOpen = !modelDropdownOpen;
        RenderBuilds(refreshEngines: false);
        UpdateActionState();
    }

    private void EngineComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (renderingEngines || jobRunning || detail is null || EngineComboBox.SelectedItem is not ComboBoxItem { Tag: string engine })
        {
            return;
        }

        if (engine == EngineMako)
        {
            spatialMode = true;
            modelDropdownOpen = false;
            RenderStatusCard();
            RenderBuilds(refreshEngines: false);
            UpdateActionState();
            return;
        }

        spatialMode = false;
        if (selectedBuild is null || UpscalerEngines.Current(detail, selectedBuild) != engine)
        {
            var start = UpscalerEngines.Recommended(detail, engine, tested);
            selectedBuild = start?.Build;
            selectedModel = start?.Model;
        }
        ShowResult(string.Empty, true);
        RenderStatusCard();
        RenderBuilds(refreshEngines: false);
        UpdateActionState();
    }

    private void BuildChip_Click(object sender, RoutedEventArgs e)
    {
        if (jobRunning || sender is not Button { Tag: BuildOption option }) return;
        selectedBuild = option.Build.Id;
        selectedModel = option.Model;
        modelDropdownOpen = false;
        ShowResult(string.Empty, true);
        RenderBuilds(refreshEngines: false);
        UpdateActionState();
    }

    private void QualityChip_Click(object sender, RoutedEventArgs e)
    {
        if (jobRunning || sender is not Button { Tag: string quality }) return;
        useGameQuality = false;
        selectedQuality = quality;
        lastPanelQuality = quality;
        ShowResult(string.Empty, true);
        UpdateActionState();
    }

    private void UseGameQualityCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (updatingUseGameQuality || jobRunning) return;
        useGameQuality = UseGameQualityCheckBox.IsChecked == true;
        selectedQuality = useGameQuality ? string.Empty : lastPanelQuality;
        ShowResult(string.Empty, true);
        UpdateActionState();
    }

    private void AntiCheatCheckBox_Changed(object sender, RoutedEventArgs e) => UpdateActionState();

    private bool IsTested(UpscalerBuildEntry build, string? model) => tested is not null && tested.Build == build.Id && tested.Model == model;
    private bool IsHelix(string build) => detail?.Builds.FirstOrDefault(e => e.Id == build)?.Engine == "helixsr";
    private bool IsDll(string build) => detail?.Builds.FirstOrDefault(e => e.Id == build)?.Engine == "dll";
    private string DllLabel(string build, string label) => IsDll(build) ? label + " · " + Localization.Get("UpscalersDllMode") : label;

    private string SelectedBadge()
    {
        var build = detail?.Builds.FirstOrDefault(entry => entry.Id == selectedBuild);
        return build is null ? string.Empty : UpscalerLabel.Badge(build.Family, build.Version, build.Models, selectedModel);
    }

    private bool AntiCheatConfirmed() =>
        detail is { AntiCheat: true } && (AntiCheatCheckBox.IsChecked == true || (detail.Install is not null && (detail.Install.AntiCheatAccepted ?? true)));

    private void UpdateActionState()
    {
        foreach (var chip in BuildListPanel.Children.OfType<Button>())
        {
            var active = chip.Tag is BuildOption option && option.Build.Id == selectedBuild && option.Model == selectedModel;
            MarkOptionCard(chip, active);
            chip.IsEnabled = !jobRunning;
        }

        var dllChosen = selectedBuild is not null && IsDll(selectedBuild);
        var helixChosen = selectedBuild is not null && IsHelix(selectedBuild);
        var showQualityChips = !dllChosen && !helixChosen;
        QualityHost.Visibility = showQualityChips ? Visibility.Visible : Visibility.Collapsed;
        UseGameQualityCard.Visibility = showQualityChips ? Visibility.Visible : Visibility.Collapsed;
        QualityLabelText.Text = Localization.Get(helixChosen ? "UpscalersHelixPick" : dllChosen ? "UpscalersDllNoOptions" : "UpscalersQualityLabel").ToUpperInvariant();

        updatingUseGameQuality = true;
        UseGameQualityCheckBox.IsChecked = useGameQuality;
        UseGameQualityCheckBox.IsEnabled = !jobRunning;
        updatingUseGameQuality = false;

        foreach (var chip in QualityRow.Children.OfType<Button>())
        {
            MarkChip(chip, !useGameQuality && Equals(chip.Tag, selectedQuality));
            chip.IsEnabled = !jobRunning;
        }

        foreach (var btn in GameListPanel.Children.OfType<Button>())
        {
            btn.IsEnabled = !jobRunning;
        }

        EngineComboBox.IsEnabled = !jobRunning && detail?.Install is null;
        RefreshButton.IsEnabled = !jobRunning && !refreshing;

        string? reason = null;
        if (detail is not null)
        {
            var summary = detail.Game;
            var installed = detail.Install is not null;
            ActionButton.Content = loadingGame
                ? Localization.Get("UpscalersLoading")
                : installed
                    ? detail.Install!.Build.Length == 0
                        ? Localization.Get("UpscalersDeactivatePlain")
                        : Localization.Format("UpscalersDeactivate", !string.IsNullOrEmpty(detail.Install.Label) ? detail.Install.Label : Localization.Get("UpscalersStateInstalled"))
                    : Localization.Format("UpscalersActivate", SelectedBadge());
            ActionButton.Style = (Style)FindResource(installed ? "DangerButtonStyle" : "PrimaryButtonStyle");

            if (summary.Running == true) reason = "running";
            else if (summary.Updating) reason = "updating";
            else if (!installed)
            {
                if (summary.State == UpscalerGameStates.Foreign || detail.Foreign is not null) reason = "foreign";
                else if (detail.AntiCheat && AntiCheatCheckBox.IsChecked != true) reason = "anti_cheat_unconfirmed";
                else if (detail.Recipe is { Installable: false }) reason = "recipe_unsupported";
                else if (selectedBuild is null) reason = "no_builds";
            }
        }

        AntiCheatPanel.Visibility = detail is { AntiCheat: true, Install: null } && !spatialMode ? Visibility.Visible : Visibility.Collapsed;
        ActionButton.Visibility = detail is not null && !spatialMode ? Visibility.Visible : Visibility.Collapsed;

        SetOptionalText(NoticeText, detail is not null && !spatialMode && UpscalerNotices.NoticeFor(detail) is { } notice ? Localization.Get(Localization.NoticeKey(notice)) : string.Empty);
        var chosenEngine = detail?.Builds.FirstOrDefault(e => e.Id == selectedBuild) is { } ch ? ch.Engine ?? "optiscaler" : null;
        SetOptionalText(GameSettingsText, detail is null || spatialMode
            ? string.Empty
            : string.Join("\n", UpscalerNotices.GameSettingsFor(detail, chosenEngine)
                .Select(entry => Localization.Format("UpscalersGameSetting", entry.Setting, entry.Value))));
        SetOptionalText(InjectText, detail?.Recipe?.Inject is { Length: > 0 } && !spatialMode ? Localization.Get("UpscalersInject") : string.Empty);
        SetOptionalText(InputHintText, spatialMode ? string.Empty : ActivationHint());
        SetOptionalText(HintText, !spatialMode && !jobRunning && reason is not null and not "anti_cheat_unconfirmed" ? Localization.ErrorMessage(reason) : string.Empty);

        ActionButton.IsEnabled = detail is not null && !jobRunning && !loadingGame && !settingsBusy && reason is null;

        UpdateReleaseChannelChips();
        RenderSettings();
        RenderGameExtras();
        RenderSources();
        RenderNeeds();
    }

    private string ActivationHint()
    {
        if (detail is not { Install: null } || jobRunning || selectedBuild is null
            || detail.Builds.FirstOrDefault(e => e.Id == selectedBuild) is not { } build)
        {
            return string.Empty;
        }

        var guide = TestedDefaults.Guidance(detail.Game.AppId);
        return TestedDefaults.DetectedInput(guide, detail, build) is { } input
            ? Localization.Format("UpscalersInputActivate", guide!.FixedQuality ? $"{input} ({Localization.Get("UpscalersQuality_quality")})" : input)
            : string.Empty;
    }

    private async void ActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (jobRunning || detail is null || selectedAppId is null) return;

        var appId = selectedAppId;
        var installing = detail.Install is null;
        ShowResult(string.Empty, true);
        jobRunning = true;
        jobKind = installing ? "install" : "uninstall";
        jobAppId = appId;
        ShowProgress(null);
        UpdateActionState();

        var response = installing
            ? await runtime.SendAsync(BuildInstallRequest())
            : await runtime.SendAsync(UpscalersRequest.Uninstall(appId, Experimental));

        if (response.Status == UpscalersResponseStatus.Ok && response.Job is { } job)
        {
            ShowProgress(job);
            pollTimer.Start();
            return;
        }

        if (response.ErrorCode == "busy" && response.Job is { State: UpscalerJobStates.Running } running)
        {
            await ResumeJobAsync(running);
            ShowResult(Localization.ErrorMessage("busy"), false);
            return;
        }

        jobRunning = false;
        HideProgress();
        ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
        UpdateActionState();
    }

    private UpscalersRequest BuildInstallRequest()
    {
        var qualityArg = useGameQuality ? null : selectedQuality;
        var baseReq = detail!.InstallRequest(selectedBuild ?? string.Empty, qualityArg ?? string.Empty, selectedModel, Experimental, AntiCheatConfirmed(), selectedRoute);
        var isOpti = detail.Builds.FirstOrDefault(b => b.Id == selectedBuild) is { Engine: null or "optiscaler" };
        var fgEnabled = isOpti && frameGenOn;
        var fgRouteArg = fgEnabled ? selectedRoute : baseReq.FrameGenRoute;
        if (!useGameQuality && !fgEnabled && (!isOpti || selectedOptiScalerRelease == "recommended")) return baseReq;

        return UpscalersRequest.Install(
            baseReq.AppId!,
            baseReq.Build ?? string.Empty,
            qualityArg,
            baseReq.Model,
            Experimental,
            baseReq.Sharpness,
            fgEnabled || baseReq.FrameGen == true,
            fgRouteArg,
            baseReq.ConfirmAntiCheat == true,
            isOpti && selectedOptiScalerRelease != "recommended" ? selectedOptiScalerRelease : null);
    }

    private void TrackJob(UpscalerJobStatus job)
    {
        jobRunning = true;
        jobKind = job.Kind;
        jobAppId = job.AppId;
        ShowProgress(job);
        UpdateActionState();
        pollTimer.Start();
    }

    private async Task ResumeJobAsync(UpscalerJobStatus job)
    {
        if (selectedAppId != job.AppId)
        {
            selectedAppId = job.AppId;
            selectionGeneration++;
            ClearModAttempt();
            detail = null;
        }
        TrackJob(job);
        await LoadOverviewAsync();
        ShowProgress(job);
    }

    private async void PollTimer_Tick(object? sender, EventArgs e)
    {
        if (polling) return;
        polling = true;
        try
        {
            var response = await runtime.SendAsync(UpscalersRequest.Job());
            if (response.Status == UpscalersResponseStatus.Ok && response.Job is { } job && job.AppId == jobAppId)
            {
                if (job.State == UpscalerJobStates.Running)
                {
                    ShowProgress(job);
                    return;
                }
                pollTimer.Stop();
                await FinishJobAsync(job);
            }
        }
        finally
        {
            polling = false;
        }
    }

    private async Task FinishJobAsync(UpscalerJobStatus? job)
    {
        var kind = jobKind;
        var appId = jobAppId;
        var message = job is null
            ? Localization.Get("UpscalersUnconfirmed")
            : job.State == UpscalerJobStates.Error ? Localization.ErrorMessage(job.Error) : string.Empty;
        var good = false;

        if (selectedAppId == appId) await LoadGameAsync();

        jobRunning = false;
        HideProgress();

        if (job is { State: UpscalerJobStates.Done })
        {
            var confirmed = detail is not null && selectedAppId == appId;
            var installed = confirmed ? detail!.Install : null;
            if (!confirmed) message = Localization.Get("UpscalersUnconfirmed");
            else if (kind == "install")
            {
                good = installed is not null && installed.Status == UpscalerGameStates.Installed;
                message = good ? Localization.Get("UpscalersApplied") : Localization.Get("UpscalersUnconfirmed");
            }
            else
            {
                good = installed is null;
                message = good ? Localization.Get("UpscalersRemovedOk") : Localization.Get("UpscalersUnconfirmed");
            }
        }

        ShowResult(message, good);
        RenderStatusCard();
        UpdateActionState();
        _ = LoadOverviewAsync(reloadGame: false);
    }

    private void ShowProgress(UpscalerJobStatus? job)
    {
        var stage = job?.Stage ?? "prepare";
        var total = job?.TotalBytes ?? 0;
        var done = job?.DoneBytes ?? 0;
        ProgressText.Text = stage switch
        {
            "download" when total > 0 => Localization.Format("UpscalersProgressDownload", Localization.Megabytes(done), Localization.Megabytes(total)),
            "download" => Localization.Get("UpscalersProgressDownloadStart"),
            "install" => Localization.Get("UpscalersProgressInstall"),
            "python" => Localization.Get("UpscalersProgressPython"),
            "unpack" => Localization.Get("UpscalersProgressUnpack"),
            "restore" => Localization.Get("UpscalersProgressRestore"),
            _ => Localization.Get("UpscalersProgressPrepare"),
        };
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressBar.IsIndeterminate = !(stage == "download" && total > 0);
        if (!ProgressBar.IsIndeterminate) ProgressBar.Value = Math.Min(1.0, (double)done / total);
    }

    private void HideProgress()
    {
        ProgressPanel.Visibility = Visibility.Collapsed;
        ProgressBar.IsIndeterminate = false;
        ProgressText.Text = string.Empty;
    }

    private void ShowResult(string text, bool good)
    {
        ResultText.Text = text;
        ResultText.Foreground = (System.Windows.Media.Brush)FindResource(good ? "SuccessBrush" : "WarnBrush");
        ResultText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void SetOptionalText(TextBlock block, string text)
    {
        block.Text = text;
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RenderGameExtras()
    {
        var idle = !gameBusy && !settingsBusy && !jobRunning && !loadingGame;
        VerifyButton.Visibility = detail?.Install is { Build.Length: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        VerifyButton.IsEnabled = idle;
        DiagnoseButton.IsEnabled = idle && detail is not null;

        var foreign = detail is not null && detail.Install is null && (detail.Foreign is not null || detail.Game.State == UpscalerGameStates.Foreign);
        AdoptForeignButton.Visibility = foreign && detail!.Foreign?.Engine != "helixsr" ? Visibility.Visible : Visibility.Collapsed;
        AdoptForeignButton.IsEnabled = idle;

        RestoreForeignButton.Visibility = detail is { Install: null, ForeignBackup: not null } ? Visibility.Visible : Visibility.Collapsed;
        RestoreForeignButton.IsEnabled = idle;

        CancelJobButton.Visibility = jobRunning ? Visibility.Visible : Visibility.Collapsed;
        CancelJobButton.IsEnabled = jobRunning;

        ExeSaveButton.IsEnabled = idle && !string.IsNullOrWhiteSpace(ExeTextBox.Text);
        ExeAutoButton.IsEnabled = idle;
        if (detail?.Exe is { } exe && !ExeTextBox.IsFocused && ExeTextBox.Text != exe)
        {
            ExeTextBox.Text = exe;
        }
    }

    private async void VerifyButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedAppId is not { } appId || gameBusy) return;
        gameBusy = true;
        UpdateActionState();
        var response = await runtime.SendAsync(UpscalersRequest.Verify(appId));
        gameBusy = false;
        if (appId != selectedAppId) return;

        if (response.Status == UpscalersResponseStatus.Ok && response.Verify is { } verdict)
        {
            if (detail?.Install is { } install)
            {
                install.Verdict = verdict.Result;
                install.Observed = verdict.Observed;
                install.Provider = verdict.Provider;
                RenderStatusCard();
            }
            ShowResult(Localization.Get("UpscalersApplied"), true);
        }
        else
        {
            ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
        }
        UpdateActionState();
    }

    private async void DiagnoseButton_Click(object sender, RoutedEventArgs e)
    {
        if (selectedAppId is not { } appId || gameBusy) return;
        gameBusy = true;
        UpdateActionState();
        var response = await runtime.SendAsync(UpscalersRequest.Diagnose(appId));
        gameBusy = false;
        UpdateActionState();

        var json = UpscalersWireCodec.SerializeResponse(response);
        try
        {
            using var doc = JsonDocument.Parse(json);
            json = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
        }
        catch { }

        var win = new Window
        {
            Title = $"Diagnóstico — {detail?.Game.Name ?? appId}",
            Width = 680,
            Height = 520,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = (System.Windows.Media.Brush)FindResource("BgPrimaryBrush"),
        };

        var grid = new Grid { Margin = new Thickness(14) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var box = new System.Windows.Controls.TextBox
        {
            Text = json,
            IsReadOnly = true,
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 12,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            AcceptsReturn = true,
        };
        grid.Children.Add(box);

        var copyBtn = new Button
        {
            Content = "Copiar diagnóstico",
            Style = (Style)FindResource("PrimaryButtonStyle"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
        };
        copyBtn.Click += (_, _) =>
        {
            System.Windows.Clipboard.SetText(json);
            copyBtn.Content = "✓ Copiado";
        };
        Grid.SetRow(copyBtn, 1);
        grid.Children.Add(copyBtn);

        win.Content = grid;
        win.ShowDialog();
    }

    private async void CancelJobButton_Click(object sender, RoutedEventArgs e)
    {
        CancelJobButton.IsEnabled = false;
        var response = await runtime.SendAsync(UpscalersRequest.Cancel(Experimental));
        if (response.Status != UpscalersResponseStatus.Ok)
        {
            ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
        }
    }

    private async void AdoptForeignButton_Click(object sender, RoutedEventArgs e) => await ForeignAsync(adopt: true);
    private async void RestoreForeignButton_Click(object sender, RoutedEventArgs e) => await ForeignAsync(adopt: false);

    private async Task ForeignAsync(bool adopt)
    {
        if (selectedAppId is not { } appId || gameBusy) return;
        gameBusy = true;
        UpdateActionState();
        var response = await runtime.SendAsync(adopt ? UpscalersRequest.AdoptForeign(appId, Experimental) : UpscalersRequest.RestoreForeign(appId, Experimental));
        gameBusy = false;
        if (appId != selectedAppId) return;

        if (response.Status == UpscalersResponseStatus.Ok)
        {
            await LoadGameAsync();
            var kept = response.Kept is { Length: > 0 } ? " · " + Localization.Get("UpscalersForeignKept") + ": " + string.Join(", ", response.Kept) : string.Empty;
            ShowResult(Localization.Get(adopt ? "UpscalersAdoptedForeign" : "UpscalersRestoredForeign") + kept, response.Kept is not { Length: > 0 });
        }
        else
        {
            ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
            UpdateActionState();
        }
    }

    private async void ExeSaveButton_Click(object sender, RoutedEventArgs e) => await SetExeAsync(ExeTextBox.Text.Trim());
    private async void ExeAutoButton_Click(object sender, RoutedEventArgs e) => await SetExeAsync(null);

    private async Task SetExeAsync(string? exe)
    {
        if (selectedAppId is not { } appId || gameBusy) return;
        gameBusy = true;
        UpdateActionState();
        var response = await runtime.SendAsync(UpscalersRequest.SetExe(appId, exe, Experimental));
        gameBusy = false;
        if (appId != selectedAppId) return;

        if (response.Status == UpscalersResponseStatus.Ok && response.Job is { State: UpscalerJobStates.Running } job)
        {
            TrackJob(job);
            return;
        }

        if (response.Status == UpscalersResponseStatus.Ok && response.Game is { } game)
        {
            detail = game;
            ExeTextBox.Text = game.Exe ?? string.Empty;
            ShowResult(Localization.Get("UpscalersApplied"), true);
            RenderDetailView();
        }
        else
        {
            ShowResult(Localization.ErrorMessage(response.ErrorCode), false);
            UpdateActionState();
        }
    }

    private async void AdvancedExpander_Expanded(object sender, RoutedEventArgs e)
    {
        advancedOpen = true;
        RenderSources();
        await LoadIniAsync();
    }

    private void AdvancedExpander_Collapsed(object sender, RoutedEventArgs e)
    {
        advancedOpen = false;
        RenderSources();
    }
}
