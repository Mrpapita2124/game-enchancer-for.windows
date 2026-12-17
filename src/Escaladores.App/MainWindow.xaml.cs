using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PanelDeControl.Core.Upscalers;
using Button = System.Windows.Controls.Button;
using Image = System.Windows.Controls.Image;
using Forms = System.Windows.Forms;

namespace Escaladores.App;

public partial class MainWindow : Window
{
    private const bool Experimental = true;
    private static readonly string[] Qualities = { "native", "quality", "balanced", "performance" };
    private static readonly string[] InGameChoices = { InGameModes.Off, InGameModes.Start, InGameModes.Always };
    private static readonly string[] Routes = { "game", "optiscaler", "anr", UpscalerPlanner.HelixFgRoute };
    private static readonly string[] OwnInputs = { "dlss", "fsr31", "fsr2", "xess" };
    private const string DefaultQuality = "quality";
    private const int MaximumCoverRequests = 3;

    private readonly UpscalerRuntime runtime = new();
    private readonly DispatcherTimer pollTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Dictionary<string, Task<BitmapImage?>> covers = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim coverGate = new(MaximumCoverRequests);
    private Forms.NotifyIcon? trayIcon;

    private UpscalerGameSummary[] games = Array.Empty<UpscalerGameSummary>();
    private UpscalerGameDetail? detail;
    private string gpuFamily = "unknown";
    private string? selectedAppId;
    private string? selectedBuild;
    private TestedDefault? tested;
    private string? selectedModel;
    private string selectedQuality = DefaultQuality;
    private string inGameMode = InGameModes.Default;
    private string? pendingInGameMode;
    private string activeFilter = "all";
    private int inGameRequest;
    private bool renderingEngines;
    private bool spatialMode;
    private bool modelDropdownOpen;
    private bool listOptionsOpen;
    private bool advancedOpen;
    private bool refreshing;
    private bool loadingGame;
    private bool jobRunning;
    private bool polling;
    private string jobKind = "";
    private string jobAppId = "";
    private long selectionGeneration;

    public MainWindow()
    {
        InitializeComponent();
        ApplyStaticLocalization();
        BuildDynamicChips();
        InitExtrasControls();
        SetupTrayIcon();

        pollTimer.Tick += PollTimer_Tick;
        Loaded += async (_, _) =>
        {
            var ver = typeof(MainWindow).Assembly.GetName().Version;
            if (ver is not null) AppVersionButton.Content = $"v{ver.Major}.{ver.Minor}.{Math.Max(0, ver.Build)}";
            _ = CheckAndAutoUpdateAsync(manual: false);
            await RefreshAsync(reloadGame: true);
        };
        Closed += (_, _) =>
        {
            pollTimer.Stop();
            if (trayIcon is not null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
                trayIcon = null;
            }
            runtime.Dispose();
        };
    }

    private void ApplyStaticLocalization()
    {
        EmptyIntroText.Text = Localization.Get("UpscalersIntro");
        InGameLabelText.Text = Localization.Get("UpscalersInGameLabel");
        BuildLabelText.Text = Localization.Get("UpscalersBuildLabel");
        QualityLabelText.Text = Localization.Get("UpscalersQualityLabel").ToUpperInvariant();
        AntiCheatNoticeText.Text = Localization.Get("UpscalersErrAntiCheat");
        AntiCheatCheckBox.Content = Localization.Get("UpscalersAntiCheatConfirm");
        CancelJobButton.Content = Localization.Get("UpscalersCancel");
        AdoptForeignButton.Content = Localization.Get("UpscalersAdoptForeign");
        RestoreForeignButton.Content = Localization.Get("UpscalersRestoreForeign");
        SharpnessCheckBox.Content = Localization.Get("UpscalersSharpness");
        Int8LabelText.Text = Localization.Get("UpscalersInt8");
        Int8ComboBox.ItemsSource = new[] { "auto", "on", "off" };
        ImageApplyButton.Content = Localization.Get("UpscalersSharpnessApply");
        ImageRestoreButton.Content = Localization.Get("UpscalersRestore");
        AdvancedExpander.Header = Localization.Get("UpscalersAdvanced");
        VerifyButton.Content = Localization.Get("UpscalersVerify");
        ExeLabelText.Text = Localization.Get("UpscalersExeLabel");
        ExeSaveButton.Content = Localization.Get("UpscalersExeSave");
        ExeAutoButton.Content = Localization.Get("UpscalersExeAuto");
        IniTitleText.Text = Localization.Get("UpscalersIniTitle");
        IniKeyLabelText.Text = Localization.Get("UpscalersIniKey");
        IniValueLabelText.Text = Localization.Get("UpscalersIniValue");
        IniSaveButton.Content = Localization.Get("UpscalersIniSave");
        ListStatusText.Text = Localization.Get("UpscalersLoading");
        ListStatusText.Visibility = Visibility.Visible;
    }

    private void BuildDynamicChips()
    {
        for (var i = 0; i < InGameChoices.Length; i++)
        {
            InGameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var chip = new Button
            {
                Tag = InGameChoices[i],
                Content = Localization.Get("UpscalersInGame_" + InGameChoices[i]),
                Style = (Style)FindResource("ChipButtonStyle"),
                Margin = i > 0 ? new Thickness(2, 0, 0, 0) : new Thickness(0),
            };
            chip.Click += InGameChip_Click;
            Grid.SetColumn(chip, i);
            InGameRow.Children.Add(chip);
        }

        for (var i = 0; i < Qualities.Length; i++)
        {
            QualityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var chip = new Button
            {
                Tag = Qualities[i],
                Content = Localization.Get("UpscalersQuality_" + Qualities[i]),
                Style = (Style)FindResource("ChipButtonStyle"),
                Margin = i > 0 ? new Thickness(2, 0, 0, 0) : new Thickness(0),
            };
            chip.Click += QualityChip_Click;
            Grid.SetColumn(chip, i);
            QualityRow.Children.Add(chip);
        }

        UpdateInGameChips();
    }

    private void ListOptionsToggleButton_Click(object sender, RoutedEventArgs e)
    {
        listOptionsOpen = !listOptionsOpen;
        ListOptionsPanel.Visibility = listOptionsOpen ? Visibility.Visible : Visibility.Collapsed;
        ListOptionsToggleButton.Content = listOptionsOpen ? "⚙ Opciones ▴" : "⚙ Opciones ▾";
        MarkChip(ListOptionsToggleButton, listOptionsOpen);
    }

    private void SetupTrayIcon()
    {
        try
        {
            System.Drawing.Icon? icon = null;
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            }

            trayIcon = new Forms.NotifyIcon
            {
                Icon = icon ?? System.Drawing.SystemIcons.Application,
                Text = "Escaladores — Activo en segundo plano",
                Visible = false,
            };

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Abrir Escaladores", null, (_, _) => Dispatcher.Invoke(RestoreFromTray));
            menu.Items.Add("Salir", null, (_, _) => Dispatcher.Invoke(Close));
            trayIcon.ContextMenuStrip = menu;
            trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        }
        catch
        {
            trayIcon = null;
        }
    }

    private void TrayButton_Click(object sender, RoutedEventArgs e)
    {
        if (trayIcon is null)
        {
            WindowState = WindowState.Minimized;
            return;
        }

        trayIcon.Visible = true;
        Hide();
        trayIcon.ShowBalloonTip(2500, "Escaladores", "Sigue activo en segundo plano (aviso en juego e inyector).", Forms.ToolTipIcon.Info);
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        if (trayIcon is not null)
        {
            trayIcon.Visible = false;
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync(reloadGame: true);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        RenderGamesList();
    }

    private void FilterButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string filter }) return;
        activeFilter = filter;
        MarkChip(FilterAllButton, activeFilter == "all");
        MarkChip(FilterInstalledButton, activeFilter == "installed");
        MarkChip(FilterEclipseButton, activeFilter == "eclipse");
        RenderGamesList();
    }

    private async void InGameChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode }) return;
        var req = ++inGameRequest;
        pendingInGameMode = mode;
        UpdateInGameChips();
        var response = await runtime.SendAsync(UpscalersRequest.InGame(mode));
        if (req != inGameRequest) return;

        pendingInGameMode = null;
        if (response.Status == UpscalersResponseStatus.Ok)
        {
            inGameMode = InGameModes.Normalize(response.InGame);
        }
        UpdateInGameChips();
    }

    private void UpdateInGameChips()
    {
        var active = pendingInGameMode ?? inGameMode;
        foreach (var chip in InGameRow.Children.OfType<Button>())
        {
            MarkChip(chip, Equals(chip.Tag, active));
        }
    }

    private async Task RefreshAsync(bool reloadGame)
    {
        if (refreshing || jobRunning) return;
        refreshing = true;
        RefreshButton.IsEnabled = false;
        try
        {
            var jobResp = await runtime.SendAsync(UpscalersRequest.Job());
            if (jobResp.Status == UpscalersResponseStatus.Ok && jobResp.Job is { State: UpscalerJobStates.Running } running)
            {
                await ResumeJobAsync(running);
                return;
            }
            await LoadOverviewAsync(reloadGame);
        }
        finally
        {
            refreshing = false;
            RefreshButton.IsEnabled = !jobRunning;
        }
    }

    private async Task LoadOverviewAsync(bool reloadGame = true)
    {
        var response = await runtime.SendAsync(UpscalersRequest.Overview());
        foreach (var failed in covers.Where(entry => entry.Value.IsCompleted && entry.Value.Result is null).Select(entry => entry.Key).ToList())
        {
            covers.Remove(failed);
        }

        if (response.Status != UpscalersResponseStatus.Ok || response.Overview is null)
        {
            games = Array.Empty<UpscalerGameSummary>();
            GpuBadgeText.Text = Localization.Format("UpscalersGpu", Localization.Get("UpscalersGpuUnknown"));
            ListStatusText.Text = Localization.ErrorMessage(response.ErrorCode);
            ListStatusText.Visibility = Visibility.Visible;
            RenderGamesList();
            return;
        }

        var overview = response.Overview;
        // Steam Deck sort order: installed upscaler / LSFG / Mako games first, then alphabetical.
        games = overview.Games
            .OrderByDescending(g => g.State is UpscalerGameStates.Installed or UpscalerGameStates.PanelUnknown || runtime.Lossless.GetProfile(g.AppId).LsfgEnabled || runtime.Lossless.GetProfile(g.AppId).MakoSpatialEnabled)
            .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        gpuFamily = overview.Gpu;
        var gpuName = !string.IsNullOrWhiteSpace(overview.GpuName)
            ? overview.GpuName!
            : overview.Gpu == "unknown" ? Localization.Get("UpscalersGpuUnknown") : overview.Gpu;
        GpuBadgeText.Text = Localization.Format("UpscalersGpu", gpuName);

        if (pendingInGameMode is null)
        {
            inGameMode = InGameModes.Normalize(overview.InGame);
            UpdateInGameChips();
        }

        var listMsg = !overview.SteamFound
            ? Localization.Get("UpscalersNoSteam")
            : games.Length == 0 ? Localization.Get("UpscalersNoGames") : string.Empty;
        ListStatusText.Text = listMsg;
        ListStatusText.Visibility = string.IsNullOrEmpty(listMsg) ? Visibility.Collapsed : Visibility.Visible;

        if (selectedAppId is not null && games.All(g => g.AppId != selectedAppId))
        {
            selectedAppId = null;
            detail = null;
            EmptyStatePanel.Visibility = Visibility.Visible;
            DetailScrollViewer.Visibility = Visibility.Collapsed;
        }

        RenderGamesList();
        if (selectedAppId is not null && reloadGame)
        {
            await LoadGameAsync();
        }
    }

    private void RenderGamesList()
    {
        GameListPanel.Children.Clear();
        var query = (SearchBox.Text ?? string.Empty).Trim();

        var filtered = games.Where(g =>
        {
            var ls = runtime.Lossless.GetProfile(g.AppId);
            var hasInstalled = g.State is UpscalerGameStates.Installed or UpscalerGameStates.PanelUnknown or UpscalerGameStates.Missing
                || ls.LsfgEnabled || ls.MakoSpatialEnabled;
            if (activeFilter == "installed" && !hasInstalled) return false;
            if (activeFilter == "eclipse" && !runtime.Eclipse.IsSupported(g.AppId)) return false;
            if (query.Length > 0 && !g.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && !g.AppId.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }).ToArray();

        foreach (var game in filtered)
        {
            var coverImg = new Image { Stretch = Stretch.UniformToFill };
            var coverBorder = new Border
            {
                Width = 32,
                Height = 48,
                CornerRadius = new CornerRadius(5),
                Background = (System.Windows.Media.Brush)FindResource("BgElevatedBrush"),
                ClipToBounds = true,
                Child = coverImg,
                Margin = new Thickness(0, 0, 10, 0),
            };

            var ls = runtime.Lossless.GetProfile(game.AppId);
            var steamApp = runtime.FindSteamGame(game.AppId);
            var eclipseEnabled = steamApp is not null
                && runtime.Eclipse.IsSupported(game.AppId)
                && runtime.Eclipse.GetStatus(game.AppId, steamApp.Root, null)?.State == "enabled";

            var hasInstalledUpscaler = game.State is UpscalerGameStates.Installed or UpscalerGameStates.PanelUnknown;
            var hasActiveChanges = hasInstalledUpscaler || ls.LsfgEnabled || ls.MakoSpatialEnabled || eclipseEnabled;
            var hasWarning = !hasActiveChanges && game.State is UpscalerGameStates.Foreign or UpscalerGameStates.Missing;

            var replacedText = FormatReplacedTechs(game, ls);
            var nativeText = FormatNativeTechs(game.Inputs);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock
            {
                Text = game.Name,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = hasActiveChanges || hasWarning ? new Thickness(0, 0, 14, 0) : new Thickness(0),
            });

            string? techLine = null;
            string techBrushKey = "TextMutedBrush";
            if (!string.IsNullOrEmpty(replacedText))
            {
                techLine = replacedText;
                techBrushKey = "SuccessBrush";
            }
            else if (!string.IsNullOrEmpty(nativeText))
            {
                techLine = nativeText;
                techBrushKey = "TextMutedBrush";
            }
            else if (hasWarning)
            {
                techLine = GameStateSummary(game);
                techBrushKey = "WarnBrush";
            }

            if (!string.IsNullOrEmpty(techLine))
            {
                info.Children.Add(new TextBlock
                {
                    Text = techLine,
                    FontSize = 11.5,
                    Foreground = (System.Windows.Media.Brush)FindResource(techBrushKey),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(0, 2, 0, 0),
                });
            }

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(coverBorder);
            Grid.SetColumn(info, 1);
            row.Children.Add(info);

            if (hasActiveChanges || hasWarning)
            {
                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = (System.Windows.Media.Brush)FindResource(hasActiveChanges ? "SuccessBrush" : "WarnBrush"),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    VerticalAlignment = System.Windows.VerticalAlignment.Top,
                    Margin = new Thickness(0, 1, 1, 0),
                    IsHitTestVisible = false,
                };
                Grid.SetColumnSpan(dot, 2);
                row.Children.Add(dot);
            }

            var isSelected = game.AppId == selectedAppId;
            var btn = new Button
            {
                Tag = game.AppId,
                Content = row,
                Style = (Style)FindResource(isSelected ? "OptionCardButtonActiveStyle" : "OptionCardButtonStyle"),
                Margin = new Thickness(0, 0, 0, 5),
                IsEnabled = !jobRunning,
            };
            btn.Click += GameRowButton_Click;
            GameListPanel.Children.Add(btn);

            _ = LoadCoverIntoAsync(coverImg, game.AppId);
        }
    }

    private static string FormatNativeTechs(string[]? inputs)
    {
        if (inputs is not { Length: > 0 }) return string.Empty;
        var list = new List<string>();
        foreach (var kind in inputs)
        {
            var label = kind.ToLowerInvariant() switch
            {
                "dlss" => "DLSS",
                "fsr31" => "FSR 3.1",
                "fsr2" => "FSR 2",
                "xess" => "XeSS",
                "dlssg" => "DLSS FG",
                "fsrfg" => "FSR FG",
                "xefg" => "XeFG",
                _ => null,
            };
            if (label is not null && !list.Contains(label))
            {
                list.Add(label);
            }
        }
        return string.Join(" · ", list);
    }

    private static string FormatReplacedTechs(UpscalerGameSummary game, PanelDeControl.Hardware.Upscalers.LosslessMakoProfile ls)
    {
        var parts = new List<string>();
        if (game.State is UpscalerGameStates.Installed or UpscalerGameStates.PanelUnknown)
        {
            parts.Add(!string.IsNullOrEmpty(game.Label) ? game.Label! : "OptiScaler");
            if (game.FrameGen == true)
            {
                var fgLabel = game.FrameGenRoute switch
                {
                    "anr" => "ANR FG",
                    "optiscaler" => "OptiFG",
                    "helixsr-fg" => "Helix FG",
                    _ => "FSR FG",
                };
                parts.Add(fgLabel);
            }
        }
        else if (ls.MakoSpatialEnabled)
        {
            parts.Add($"Mako {ls.ScalingType}");
        }

        if (ls.LsfgEnabled)
        {
            parts.Add(ls.Mode == "adaptive" ? $"LSFG {ls.TargetFps} FPS" : $"LSFG ×{ls.Multiplier}");
        }

        return string.Join(" · ", parts);
    }

    private static string GameStateSummary(UpscalerGameSummary game)
    {
        var parts = new List<string>();
        switch (game.State)
        {
            case UpscalerGameStates.Installed:
                parts.Add(!string.IsNullOrEmpty(game.Label) ? game.Label! : Localization.Get("UpscalersStateInstalled"));
                break;
            case UpscalerGameStates.Missing:
                parts.Add(Localization.Get("UpscalersStateMissing"));
                break;
            case UpscalerGameStates.Foreign:
                parts.Add(Localization.Get("UpscalersStateForeign"));
                break;
            case UpscalerGameStates.PanelUnknown:
                parts.Add(Localization.Get("UpscalersStateInstalledUnknown"));
                break;
        }

        if (game.Running == true) parts.Add(Localization.Get("UpscalersStateRunning"));
        if (game.Updating) parts.Add(Localization.Get("UpscalersStateUpdating"));
        return string.Join(" · ", parts);
    }

    private async Task LoadCoverIntoAsync(Image target, string appId)
    {
        var img = await GetCoverAsync(appId);
        if (img is not null) target.Source = img;
    }

    private Task<BitmapImage?> GetCoverAsync(string appId)
    {
        if (!covers.TryGetValue(appId, out var task))
        {
            task = FetchCoverAsync(appId);
            covers[appId] = task;
        }
        return task;
    }

    private async Task<BitmapImage?> FetchCoverAsync(string appId)
    {
        await coverGate.WaitAsync();
        try
        {
            var response = await runtime.SendAsync(UpscalersRequest.Cover(appId));
            if (response.Status != UpscalersResponseStatus.Ok || response.Cover is not { Data.Length: > 0 } cover)
            {
                return null;
            }

            var bytes = Convert.FromBase64String(cover.Data);
            var bitmap = new BitmapImage();
            using var ms = new MemoryStream(bytes);
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
        finally
        {
            coverGate.Release();
        }
    }

    private void MarkChip(Button button, bool active) =>
        button.Style = (Style)FindResource(active ? "ChipButtonActiveStyle" : "ChipButtonStyle");

    private void MarkOptionCard(Button button, bool active) =>
        button.Style = (Style)FindResource(active ? "OptionCardButtonActiveStyle" : "OptionCardButtonStyle");
}
