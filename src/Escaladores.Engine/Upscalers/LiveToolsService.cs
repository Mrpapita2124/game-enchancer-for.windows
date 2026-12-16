using System.Runtime.InteropServices;

namespace PanelDeControl.Hardware.Upscalers;

/// <summary>
/// Sends the OptiScaler menu toggle key (Insert) to the active game and manages per-game capture folders.
/// </summary>
public static class LiveToolsService
{
    public static string CapturesFolder(string appId)
    {
        var dir = Path.Combine(UpscalerPaths.Root, "captures", appId);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static IReadOnlyList<string> ListCaptures(string appId)
    {
        var dir = Path.Combine(UpscalerPaths.Root, "captures", appId);
        if (!Directory.Exists(dir)) return Array.Empty<string>();
        return Directory.EnumerateFiles(dir, "*.png")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Take(20)
            .ToList();
    }

    public static void SendInsertKey()
    {
        const byte VkInsert = 0x2D;
        const uint KeyeventfKeyup = 0x0002;
        keybd_event(VkInsert, 0, 0, UIntPtr.Zero);
        Thread.Sleep(40);
        keybd_event(VkInsert, 0, KeyeventfKeyup, UIntPtr.Zero);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
}
