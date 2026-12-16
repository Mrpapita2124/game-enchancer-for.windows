using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PanelDeControl.Core.Upscalers;
using Button = System.Windows.Controls.Button;
using Panel = System.Windows.Controls.Panel;

namespace Escaladores.App;

public partial class MainWindow
{
    private const string ModKey = "";
    private readonly Dictionary<string, UpscalerCandidate> suggestions = new();
    private readonly PasswordBox modPasswordBox = new() { Margin = new Thickness(0, 6, 0, 6) };
    private (string Key, string Text, bool Antivirus)? sourceError;
    private UpscalerCandidate? attempted;
    private UpscalerCandidate? lockedFile;
    private bool passwordPromptVisible;

    private static string ShortName(string name) =>
        name.Length > 34 ? name.Substring(0, 19) + "…" + name.Substring(name.Length - 13) : name;

    private static Uri? PageOf(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var page) && page.Scheme == Uri.UriSchemeHttps ? page : null;

    private void ClearModAttempt()
    {
        sourceError = null;
        attempted = null;
        lockedFile = null;
        passwordPromptVisible = false;
        modPasswordBox.Password = string.Empty;
        suggestions.Clear();
    }

    private void RenderNeeds()
    {
        NeedsPanel.Children.Clear();
        foreach (var need in detail?.Recipe?.Needs ?? Array.Empty<string>())
        {
            var key = need switch
            {
                "reframework" => "UpscalersNeedReframework",
                "nvngx_dlss" => "UpscalersNeedNvngxDlss",
                "anti_cheat_off" => "UpscalersNeedAntiCheatOff",
                _ => null,
            };
            if (key is not null)
            {
                NeedsPanel.Children.Add(new TextBlock
                {
                    Text = Localization.Get(key),
                    Foreground = (System.Windows.Media.Brush)FindResource("WarnBrush"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 6),
                });
            }
        }

        foreach (var dependency in detail?.Recipe?.Dependencies ?? Array.Empty<UpscalerDependencyStatus>())
        {
            if (dependency.State == "user_file")
            {
                NeedsPanel.Children.Add(BuildUserFileCard(dependency));
                continue;
            }

            var name = dependency.Name ?? dependency.Id;
            string? text = dependency switch
            {
                { State: "missing" } => Localization.Format("UpscalersNeedRuntime", name),
                { State: "outdated" } => Localization.Format("UpscalersNeedRuntimeOutdated", name, dependency.Required ?? "—"),
                _ => null,
            };
            if (text is null) continue;

            NeedsPanel.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = (System.Windows.Media.Brush)FindResource("WarnBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
            });
            if (PageOf(dependency.Url) is { } page)
            {
                NeedsPanel.Children.Add(MakeDownloadButton(page));
            }
        }

        NeedsPanel.Visibility = NeedsPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Border BuildUserFileCard(UpscalerDependencyStatus dependency)
    {
        var idle = !gameBusy && !jobRunning;
        var state = dependency.UserState ?? "missing";
        var missing = state == "missing";
        var page = PageOf(dependency.Url);
        var status = missing ? Localization.Get("UpscalersUserFileMissing") : dependency.Installed ?? dependency.Filename ?? string.Empty;
        var caption = missing
            ? Localization.Format("UpscalersUserFileWhere", dependency.Required ?? "—", page is null ? string.Empty : page.Host.Replace("www.", string.Empty))
            : state == "avoid" ? Localization.Format("UpscalersUserFileAvoid", dependency.Installed ?? string.Empty, dependency.Required ?? "—")
            : state == "other_version" ? Localization.Format("UpscalersUserFileRecommended", dependency.Required ?? "—")
            : null;

        var (card, rows) = BuildInfoCard(dependency.Name ?? dependency.Id, status, caption);

        if (suggestions.TryGetValue(dependency.Id, out var found) && (missing || found.Filename != dependency.Filename))
        {
            rows.Children.Add(MakeActionButton(Localization.Format("UpscalersUserFileUse", found.Filename), idle, () => UseSuggestion(dependency.Id)));
        }
        if (state != "ready" && page is not null)
        {
            rows.Children.Add(MakeDownloadButton(page));
        }

        rows.Children.Add(MakeActionButton(Localization.Get(missing ? "UpscalersBrowse" : "UpscalersUserFileChange"), idle, () => BrowseSource(dependency.Id)));

        if (!missing)
        {
            var remove = MakeActionButton(Localization.Get("UpscalersModRemove"), idle, () => _ = SourceCallAsync(dependency.Id, runtime.SendAsync(UpscalersRequest.RemoveUserFile(selectedAppId!, dependency.Id, Experimental))));
            remove.Style = (Style)FindResource("DangerButtonStyle");
            rows.Children.Add(remove);
        }

        AddSourceError(rows, dependency.Id);
        return card;
    }

    private void RenderSources()
    {
        if (modPasswordBox.Parent is Panel prevParent)
        {
            prevParent.Children.Remove(modPasswordBox);
        }

        ModHostPanel.Children.Clear();
        SourcesPanel.Children.Clear();

        var idle = !gameBusy && !settingsBusy && !jobRunning && !loadingGame;
        var mod = detail?.Mod;
        var blocked = mod is { Blocked: true };
        var present = mod is { Removed: not true, Blocked: not true } ? mod : null;
        var needed = UpscalerModNeed.Known(detail) && detail!.Recipe?.Needs?.Contains("mod") == true;
        var modGame = UpscalerModNeed.Known(detail) || mod is not null;
        var asCard = needed || mod is not null;

        SourcesPanel.Visibility = detail is not null && advancedOpen && modGame && !asCard ? Visibility.Visible : Visibility.Collapsed;
        ModHostPanel.Visibility = detail is not null && modGame && asCard ? Visibility.Visible : Visibility.Collapsed;

        if (detail is null || !modGame)
        {
            return;
        }

        if (!asCard)
        {
            SourcesPanel.Children.Add(new TextBlock
            {
                Text = Localization.Get("UpscalersSourcesTitle"),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 6),
            });
            SourcesPanel.Children.Add(MakeActionButton(Localization.Get("UpscalersModAdd"), idle, () => BrowseSource(ModKey)));
            AddSourceError(SourcesPanel, ModKey);
            if (passwordPromptVisible)
            {
                SourcesPanel.Children.Add(modPasswordBox);
            }
            return;
        }

        var modName = UpscalerModNeed.Name(detail);
        var state = mod is { Removed: true } ? Localization.Get("UpscalersModStateRemoving")
            : blocked ? Localization.Get("UpscalersModStateBlocked")
            : present is null ? Localization.Get("UpscalersUserFileMissing")
            : present.Applied ? Localization.Get("UpscalersModStateActive")
            : Localization.Get("UpscalersModStateReady");

        var caption = present?.Filename is { Length: > 0 } filename ? ShortName(filename)
            : mod is null && needed ? Localization.Get("UpscalersModRequired")
            : null;

        var locked = present is null && !blocked && passwordPromptVisible;
        if (locked && lockedFile is { } lf)
        {
            caption = ShortName(lf.Filename);
        }

        var cardTitle = modName is null
            ? Localization.Get("UpscalersModTitle")
            : Localization.Format("UpscalersModNamed", modName);
        var (card, rows) = BuildInfoCard(cardTitle, state, caption);

        if (locked)
        {
            rows.Children.Add(new TextBlock
            {
                Text = Localization.Get("UpscalersModPassword"),
                FontSize = 12,
                Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush"),
                Margin = new Thickness(0, 4, 0, 0),
            });
            rows.Children.Add(modPasswordBox);
            rows.Children.Add(MakeActionButton(Localization.Get("UpscalersModUsePassword"), !gameBusy, UseModPassword));
            rows.Children.Add(MakeActionButton(Localization.Get("UpscalersCancel"), !gameBusy, () =>
            {
                passwordPromptVisible = false;
                lockedFile = null;
                modPasswordBox.Password = string.Empty;
                sourceError = null;
                RenderSources();
            }));
            AddSourceError(rows, ModKey);
            ModHostPanel.Children.Add(card);
            return;
        }

        if (blocked)
        {
            rows.Children.Add(new TextBlock
            {
                Text = Localization.Get("UpscalersModBlockedNote"),
                Foreground = (System.Windows.Media.Brush)FindResource("WarnBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 6),
            });
            rows.Children.Add(MakeProtectionHistoryButton());
        }

        if (suggestions.TryGetValue(ModKey, out var found) && present is null)
        {
            rows.Children.Add(MakeActionButton(Localization.Format("UpscalersUserFileUse", found.Filename), idle, () => UseSuggestion(ModKey)));
        }

        if (present is null && PageOf(UpscalerModNeed.Download(detail)) is { } page)
        {
            rows.Children.Add(MakeDownloadButton(page));
        }

        rows.Children.Add(MakeActionButton(Localization.Get(present is null ? "UpscalersBrowse" : "UpscalersUserFileChange"), idle, () => BrowseSource(ModKey)));

        if (present is not null)
        {
            var remove = MakeActionButton(Localization.Get("UpscalersModRemove"), idle, () => _ = SourceCallAsync(ModKey, runtime.SendAsync(UpscalersRequest.RemoveMod(selectedAppId!, Experimental))));
            remove.Style = (Style)FindResource("DangerButtonStyle");
            rows.Children.Add(remove);
        }

        AddSourceError(rows, ModKey);
        ModHostPanel.Children.Add(card);
    }

    private (Border Card, StackPanel Rows) BuildInfoCard(string title, string status, string? caption)
    {
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        header.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });

        var stateText = new TextBlock
        {
            Text = status,
            FontSize = 12,
            Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush"),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(stateText, 1);
        header.Children.Add(stateText);

        var rows = new StackPanel();
        rows.Children.Add(header);
        if (!string.IsNullOrEmpty(caption))
        {
            rows.Children.Add(new TextBlock
            {
                Text = caption,
                FontSize = 12,
                Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 6),
            });
        }

        var border = new Border
        {
            Style = (Style)FindResource("CardBorderStyle"),
            Margin = new Thickness(0, 0, 0, 8),
            Child = rows,
        };
        return (border, rows);
    }

    private Button MakeActionButton(string text, bool enabled, Action onClick)
    {
        var btn = new Button
        {
            Content = text,
            Style = (Style)FindResource("SecondaryButtonStyle"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 4, 0, 0),
            IsEnabled = enabled,
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private Button MakeDownloadButton(Uri page) =>
        MakeActionButton(Localization.Get("UpscalersNeedOpen"), true, () => OpenExternalUri(page));

    private Button MakeProtectionHistoryButton() =>
        MakeActionButton(Localization.Get("UpscalersProtectionHistory"), true, () => OpenExternalUri(new Uri("windowsdefender://threat")));

    private void AddSourceError(Panel rows, string key)
    {
        if (sourceError is not { } error || error.Key != key) return;
        rows.Children.Add(new TextBlock
        {
            Text = error.Text,
            Foreground = (System.Windows.Media.Brush)FindResource("WarnBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        });
        if (error.Antivirus)
        {
            rows.Children.Add(MakeProtectionHistoryButton());
        }
    }

    private async void RefreshSuggestions(string appId)
    {
        var keys = new List<string>();
        if (UpscalerModNeed.Missing(detail)) keys.Add(ModKey);
        keys.AddRange((detail?.Recipe?.Dependencies ?? Array.Empty<UpscalerDependencyStatus>())
            .Where(d => d.State == "user_file" && d.UserState is not "ready")
            .Select(d => d.Id));

        var next = new Dictionary<string, UpscalerCandidate>();
        foreach (var key in keys)
        {
            var resp = await runtime.SendAsync(UpscalersRequest.SuggestFile(appId, key == ModKey ? null : key));
            if (appId != selectedAppId) return;
            if (resp.Candidates?.Candidates is { Length: > 0 } list)
            {
                next[key] = list[0];
            }
        }

        suggestions.Clear();
        foreach (var item in next) suggestions[item.Key] = item.Value;
        RenderSources();
        RenderNeeds();
    }

    private void BrowseSource(string key)
    {
        if (selectedAppId is not { } appId || gameBusy) return;
        var req = UpscalersRequest.PickFile(appId, key == ModKey ? null : key, null, Experimental);
        _ = SourceCallAsync(key, runtime.SendAsync(req));
    }

    private void UseSuggestion(string key)
    {
        if (selectedAppId is not { } appId || gameBusy || !suggestions.TryGetValue(key, out var candidate)) return;
        attempted = candidate;
        var req = key == ModKey
            ? UpscalersRequest.AddMod(appId, candidate.Path, null, Experimental)
            : UpscalersRequest.AddUserFile(appId, key, candidate.Path, Experimental);
        _ = SourceCallAsync(key, runtime.SendAsync(req));
    }

    private void UseModPassword()
    {
        if (selectedAppId is not { } appId || gameBusy || lockedFile is null || string.IsNullOrEmpty(modPasswordBox.Password)) return;
        var req = UpscalersRequest.AddMod(appId, lockedFile.Path, modPasswordBox.Password, Experimental);
        _ = SourceCallAsync(ModKey, runtime.SendAsync(req));
    }

    private async Task SourceCallAsync(string key, Task<UpscalersResponse> call)
    {
        if (selectedAppId is not { } appId) return;
        gameBusy = true;
        sourceError = null;
        UpdateActionState();
        var response = await call;
        gameBusy = false;
        if (appId != selectedAppId) return;

        if (response.Status == UpscalersResponseStatus.Ok)
        {
            passwordPromptVisible = false;
            lockedFile = null;
            modPasswordBox.Password = string.Empty;
            attempted = null;
            await LoadGameAsync();
            return;
        }

        if (response.ErrorCode == "cancelled")
        {
            UpdateActionState();
            return;
        }

        if (key == ModKey && response.ErrorCode is "mod_password" or "mod_password_wrong")
        {
            if (attempted is not null) lockedFile = attempted;
            passwordPromptVisible = true;
            if (response.ErrorCode == "mod_password_wrong")
            {
                sourceError = (key, Localization.ErrorMessage("mod_password_wrong"), false);
            }
            UpdateActionState();
            return;
        }

        var antivirus = response.ErrorCode == "antivirus";
        sourceError = (key, Localization.ErrorMessage(response.ErrorCode), antivirus);
        UpdateActionState();
    }

    private void OpenExternalUri(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            ShowResult(Localization.Get("UpscalersErrOpenPage"), false);
        }
    }
}
