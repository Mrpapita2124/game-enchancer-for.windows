namespace PanelDeControl.Hardware;

internal static class PanelData
{
    public static string Folder(string name)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "Escaladores", name);
    }
}
