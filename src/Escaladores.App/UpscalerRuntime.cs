using System.IO;
using PanelDeControl.Core.FileSystem;
using PanelDeControl.Core.Steam;
using PanelDeControl.Core.Upscalers;
using PanelDeControl.Hardware;
using PanelDeControl.Hardware.Themes;
using PanelDeControl.Hardware.Upscalers;

namespace Escaladores.App;

/// <summary>
/// Hosts the in-process UpscalerService, EclipseModService, LosslessScalingService (LSFG &amp; MAKO bridge),
/// process injector, and in-game badge overlay.
/// </summary>
public sealed class UpscalerRuntime : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private readonly InGameOverlayWindow inGameOverlay;
    private readonly UpscalerInjector injector;
    private readonly InGameBadgeService inGameBadge;
    private bool disposed;

    public UpscalerService Service { get; }
    public SteamGames SteamGames { get; }
    public EclipseModService Eclipse { get; }
    public LosslessScalingService Lossless { get; }
    public AutoUpdaterService Updater { get; }
    public XeFgRuntimeService XeFg { get; }
    public UpscalerData Data { get; }

    public UpscalerRuntime()
    {
        Data = UpscalerData.LoadEmbedded();
        var store = new UpscalerStateStore(UpscalerPaths.StateFile);
        var steam = new SteamInstallation();
        var steamDevTools = new SteamDevTools();
        var steamRoots = new SteamRootSource(steam);
        Func<IReadOnlyList<string>> steamRootList = steamRoots.Roots;
        Func<IReadOnlyList<string>> runningImages = RunningImages.Read;
        var identity = new DeviceIdentityReader(DeviceCatalogResource.TryLoad());
        SteamGames = new SteamGames(PhysicalFileSystem.Instance, steamRootList);

        Service = new UpscalerService(
            Data,
            store,
            new AssetCache(UpscalerPaths.CacheRoot, UpscalerPaths.Tar),
            PhysicalFileSystem.Instance,
            SteamGames,
            runningImages,
            () => GpuFamilyReader.Read(Data.GpuRules),
            () => identity.Read().Profile?.Key,
            launchOptions: new SteamLaunchOptions(steamDevTools),
            vcRuntime: new VcRuntimeProbe().InstalledVersion,
            helix: HelixSr.ForCatalog(Data.Catalog, UpscalerPaths.Root),
            latest: new LatestReleases(Data.Catalog.Tracks, Path.Combine(UpscalerPaths.Root, "latest-releases.json")));

        Eclipse = new EclipseModService();
        Lossless = new LosslessScalingService(() => SteamGames.Libraries());
        Updater = new AutoUpdaterService();
        XeFg = new XeFgRuntimeService();

        injector = new UpscalerInjector(Service.InjectTargets);
        Service.InstallsChanged += injector.Refresh;

        var badgeGames = new SteamGames(PhysicalFileSystem.Instance, steamRootList);
        inGameOverlay = new InGameOverlayWindow();
        inGameBadge = new InGameBadgeService(
            store,
            Data,
            () => store.InstalledAppIds
                .Select(appId => (AppId: appId, Root: badgeGames.Find(appId)?.Root))
                .Where(game => game.Root is not null)
                .ToDictionary(game => game.AppId, game => game.Root!, StringComparer.Ordinal),
            inGameOverlay,
            ForegroundProcessReader.Read,
            new InGameFactsReader(UpscalerService.IsInstalled, Data.Catalog.AnrProvider));

        _ = Task.Run(() => injector.RunAsync(lifetime.Token));
        _ = Task.Run(() => inGameBadge.RunAsync(lifetime.Token));
    }

    public Task<UpscalersResponse> SendAsync(UpscalersRequest request, CancellationToken cancellationToken = default) =>
        Service.HandleAsync(request, cancellationToken);

    public SteamApp? FindSteamGame(string appId) => SteamGames.Find(appId);

    public IReadOnlyList<string> GetRunningImages() => RunningImages.Read();

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        lifetime.Cancel();
        inGameOverlay.Dispose();
        lifetime.Dispose();
    }
}
