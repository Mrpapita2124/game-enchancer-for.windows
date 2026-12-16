using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PanelDeControl.Hardware.Upscalers;

public sealed record EclipseModStatus(
    string AppId,
    string Url,
    string State,
    bool Older,
    bool IsDirectDownload,
    long TestedBuild);

public sealed class EclipseModException : Exception
{
    public string Code { get; }
    public EclipseModException(string code, string? message = null) : base(message ?? code) => Code = code;
}

/// <summary>
/// Reversible per-game Eclipse optimization packs (Nexus Mods & direct Eclipse packages).
/// Full Windows port of py_modules/upscalers/eclipse.py with atomic backup/restore receipts.
/// </summary>
public sealed class EclipseModService
{
    private const string ResourceName = "PanelDeControl.Hardware.Upscalers.eclipse.json";
    private static readonly HashSet<string> PackExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pak", ".ucas", ".utoc" };
    private static readonly Regex V2PartRegex = new(@"^v2(?:\W|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly Dictionary<string, EclipseRecipe> catalog;
    private readonly string storeDir;

    public EclipseModService(string? storeDirectory = null)
    {
        storeDir = storeDirectory ?? Path.Combine(UpscalerPaths.Root, "eclipse");
        catalog = LoadCatalog();
    }

    public bool IsSupported(string appId) => catalog.ContainsKey(appId);

    public IReadOnlyCollection<string> SupportedAppIds => catalog.Keys;

    public EclipseModStatus? GetStatus(string appId, string gameRoot, string? buildId)
    {
        if (!catalog.TryGetValue(appId, out var recipe))
        {
            return null;
        }

        var receiptPath = Path.Combine(storeDir, appId, "receipt.json");
        var state = "off";
        if (File.Exists(receiptPath))
        {
            state = "changed";
            try
            {
                var rootFull = Path.GetFullPath(gameRoot);
                var data = JsonSerializer.Deserialize<EclipseReceipt>(File.ReadAllText(receiptPath), JsonOpts);
                if (data is not null && data.Complete)
                {
                    var packsOnly = buildId is not null && recipe.PacksOnlyBuilds is not null && recipe.PacksOnlyBuilds.Contains(buildId);
                    var compatible = !packsOnly || data.Files.Keys.All(name => PackExtensions.Contains(Path.GetExtension(name)));
                    if (compatible
                        && string.Equals(data.Build, buildId ?? string.Empty, StringComparison.Ordinal)
                        && string.Equals(data.Root, rootFull, StringComparison.OrdinalIgnoreCase)
                        && data.Files.All(kv => MatchesStamp(SafePath(rootFull, kv.Key), kv.Value.Stamp)))
                    {
                        state = "active";
                    }
                }
            }
            catch
            {
                // Interrupted or externally modified install can still be disabled/restored.
            }
        }

        var url = !string.IsNullOrWhiteSpace(recipe.DownloadUrl)
            ? recipe.DownloadUrl!
            : $"https://www.nexusmods.com/{recipe.Page}?tab=files&file_id={recipe.FileId}";
        var older = !string.IsNullOrEmpty(buildId) && long.TryParse(buildId, out var currentBuild) && currentBuild > recipe.Build;

        return new EclipseModStatus(appId, url, state, older, !string.IsNullOrWhiteSpace(recipe.DownloadUrl), recipe.Build);
    }

    public string? FindSuggestedArchive(string appId)
    {
        if (!catalog.TryGetValue(appId, out var recipe))
        {
            return null;
        }

        var folders = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        }.Where(Directory.Exists);

        var keywords = new List<string>();
        if (!string.IsNullOrWhiteSpace(recipe.DownloadUrl))
        {
            keywords.Add(Path.GetFileNameWithoutExtension(recipe.DownloadUrl));
        }
        if (!string.IsNullOrWhiteSpace(recipe.Page))
        {
            var gameSlug = recipe.Page.Split('/')[0];
            if (gameSlug.Length >= 4) keywords.Add(gameSlug);
            keywords.Add("eclipse");
        }
        if (!string.IsNullOrWhiteSpace(recipe.Project))
        {
            keywords.Add(recipe.Project);
        }

        var candidates = new List<FileInfo>();
        foreach (var folder in folders)
        {
            try
            {
                foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
                {
                    var ext = file.Extension.ToLowerInvariant();
                    if (ext is not (".zip" or ".7z" or ".rar")) continue;
                    var name = file.Name;
                    if (keywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase))
                        || name.Contains("eclipse", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("Graphics_Opt_Mod", StringComparison.OrdinalIgnoreCase))
                    {
                        candidates.Add(file);
                    }
                }
            }
            catch
            {
            }
        }

        return candidates.OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
    }

    public void Enable(string appId, string gameRoot, string? buildId, string archivePath, Func<IReadOnlyList<string>> runningImages)
    {
        if (!catalog.TryGetValue(appId, out var recipe))
        {
            throw new EclipseModException("unsupported");
        }

        if (!File.Exists(archivePath))
        {
            throw new EclipseModException("layout");
        }

        var rootFull = Path.GetFullPath(gameRoot);
        var folder = Path.Combine(storeDir, appId);
        var receiptPath = Path.Combine(folder, "receipt.json");
        if (File.Exists(receiptPath))
        {
            throw new EclipseModException("conflict");
        }

        if (IsGameRunning(rootFull, runningImages))
        {
            throw new EclipseModException("game_running");
        }

        Directory.CreateDirectory(storeDir);
        var staging = Path.Combine(storeDir, ".staging-" + Guid.NewGuid().ToString("N"));
        var payload = Path.Combine(staging, "files");
        var journal = Path.Combine(staging, "journal");
        Directory.CreateDirectory(payload);
        Directory.CreateDirectory(journal);

        try
        {
            Dictionary<string, string> mapping;
            if (!string.IsNullOrEmpty(recipe.PackageRoot))
            {
                if (!string.IsNullOrEmpty(recipe.Sha256))
                {
                    var actualHash = Sha256File(archivePath);
                    if (!string.Equals(actualHash, recipe.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new EclipseModException("layout", "SHA-256 mismatch for Eclipse package.");
                    }
                }

                var anchor = SafePath(rootFull, recipe.Anchor ?? string.Empty);
                if (!File.Exists(anchor) && !Directory.Exists(anchor))
                {
                    throw new EclipseModException("layout", "Expected game anchor file/folder not found.");
                }

                mapping = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var rel in recipe.Files ?? Array.Empty<string>())
                {
                    SafePath(rootFull, rel);
                    mapping[rel] = $"{recipe.PackageRoot}/{rel}";
                }

                ExtractMappedFiles(archivePath, mapping, payload);
            }
            else
            {
                var members = ListArchiveMembers(archivePath);
                mapping = ResolveNexusLayout(rootFull, archivePath, members, recipe);
                if (buildId is not null && recipe.PacksOnlyBuilds is not null && recipe.PacksOnlyBuilds.Contains(buildId))
                {
                    mapping = mapping.Where(kv => PackExtensions.Contains(Path.GetExtension(kv.Key)))
                        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
                    if (mapping.Count == 0)
                    {
                        throw new EclipseModException("layout");
                    }
                }

                ExtractMappedFiles(archivePath, mapping, payload);
            }

            var filesRecord = new Dictionary<string, EclipseFileRecord>(StringComparer.Ordinal);
            var index = 0;
            foreach (var rel in mapping.Keys)
            {
                var target = SafePath(rootFull, rel);
                var extracted = Path.Combine(payload, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(extracted))
                {
                    throw new EclipseModException("layout", $"Missing extracted file: {rel}");
                }

                string? originalHash = null;
                if (File.Exists(target))
                {
                    originalHash = Sha256File(target);
                    File.Copy(target, Path.Combine(journal, index.ToString()), overwrite: true);
                }

                filesRecord[rel] = new EclipseFileRecord
                {
                    Backup = index.ToString(),
                    Original = originalHash,
                    Mod = Sha256File(extracted),
                };
                index++;
            }

            var newDirs = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var rel in filesRecord.Keys)
            {
                var dir = Path.GetDirectoryName(SafePath(rootFull, rel));
                while (!string.IsNullOrEmpty(dir) && dir.Length > rootFull.Length && dir.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                {
                    if (!Directory.Exists(dir))
                    {
                        newDirs.Add(Path.GetRelativePath(rootFull, dir).Replace('\\', '/'));
                    }
                    dir = Path.GetDirectoryName(dir);
                }
            }

            var receipt = new EclipseReceipt
            {
                Root = rootFull,
                Build = buildId ?? string.Empty,
                Complete = false,
                Files = filesRecord,
                Dirs = newDirs.ToList(),
            };

            File.WriteAllText(Path.Combine(journal, "receipt.json"), JsonSerializer.Serialize(receipt, JsonOpts));

            if (IsGameRunning(rootFull, runningImages))
            {
                throw new EclipseModException("game_running");
            }

            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
            Directory.Move(journal, folder);

            try
            {
                foreach (var (rel, item) in filesRecord)
                {
                    var target = SafePath(rootFull, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    var src = Path.Combine(payload, rel.Replace('/', Path.DirectorySeparatorChar));
                    File.Copy(src, target, overwrite: true);
                    item.Stamp = ComputeStamp(target);
                }

                receipt.Complete = true;
                File.WriteAllText(receiptPath, JsonSerializer.Serialize(receipt, JsonOpts));
            }
            catch
            {
                Disable(appId, gameRoot, buildId, runningImages);
                throw;
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
            catch { }
        }
    }

    public void Disable(string appId, string gameRoot, string? buildId, Func<IReadOnlyList<string>> runningImages)
    {
        var folder = Path.Combine(storeDir, appId);
        var receiptPath = Path.Combine(folder, "receipt.json");
        if (!File.Exists(receiptPath))
        {
            return;
        }

        var rootFull = Path.GetFullPath(gameRoot);
        if (IsGameRunning(rootFull, runningImages))
        {
            throw new EclipseModException("game_running");
        }

        var data = JsonSerializer.Deserialize<EclipseReceipt>(File.ReadAllText(receiptPath), JsonOpts);
        if (data is null)
        {
            Directory.Delete(folder, recursive: true);
            return;
        }

        foreach (var (rel, item) in data.Files)
        {
            var target = SafePath(rootFull, rel);
            var currentHash = File.Exists(target) ? Sha256File(target) : null;
            var missingOriginal = currentHash is null && item.Original is not null && string.Equals(data.Build, buildId ?? string.Empty, StringComparison.Ordinal);
            if (!missingOriginal && !string.Equals(currentHash, item.Mod, StringComparison.OrdinalIgnoreCase))
            {
                continue; // Steam or the user already replaced this file.
            }

            if (item.Original is not null)
            {
                var backup = Path.Combine(folder, item.Backup);
                if (File.Exists(backup))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(backup, target, overwrite: true);
                }
            }
            else if (File.Exists(target))
            {
                File.Delete(target);
            }
        }

        for (var i = data.Dirs.Count - 1; i >= 0; i--)
        {
            var dir = SafePath(rootFull, data.Dirs[i]);
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
            }
        }

        Directory.Delete(folder, recursive: true);
    }

    private static Dictionary<string, string> ResolveNexusLayout(string rootFull, string archivePath, List<string> members, EclipseRecipe recipe)
    {
        string? exeFull = null;
        string? packsDir = null;

        if (!string.IsNullOrEmpty(recipe.Exe))
        {
            var matches = new List<string>();
            foreach (var sub in Directory.EnumerateDirectories(rootFull))
            {
                var win64 = Path.Combine(sub, "Binaries", "Win64");
                if (!Directory.Exists(win64)) continue;
                foreach (var file in Directory.EnumerateFiles(win64))
                {
                    if (string.Equals(Path.GetFileName(file), recipe.Exe, StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Add(file);
                    }
                }
            }

            if (matches.Count != 1)
            {
                throw new EclipseModException("layout", $"No se encontró {recipe.Exe} en */Binaries/Win64 del juego (encontrados: {matches.Count}).");
            }

            exeFull = matches[0];
            var projectDir = Directory.GetParent(Directory.GetParent(Path.GetDirectoryName(exeFull)!)!.FullName)!.FullName;
            packsDir = Path.Combine(projectDir, "Content", "Paks");
        }
        else if (!string.IsNullOrEmpty(recipe.Project))
        {
            packsDir = Path.Combine(rootFull, recipe.Project, "Content", "Paks");
            var archiveName = Path.GetFileName(archivePath);
            if (!archiveName.Contains("wuchang", StringComparison.OrdinalIgnoreCase)
                && !members.Any(m => m.Contains(recipe.Project, StringComparison.OrdinalIgnoreCase)))
            {
                throw new EclipseModException("layout");
            }
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in members)
        {
            var norm = member.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrEmpty(norm) || norm.EndsWith('/')) continue;
            var parts = norm.Split('/');
            var fileName = parts[^1];
            var ext = Path.GetExtension(fileName).ToLowerInvariant();

            if (recipe.StandardVariant == true && parts.Take(parts.Length - 1).Any(p => V2PartRegex.IsMatch(p)))
            {
                continue;
            }

            if (ext is ".txt" or ".md")
            {
                continue;
            }

            string target;
            if (exeFull is not null && string.Equals(fileName, Path.GetFileName(exeFull), StringComparison.OrdinalIgnoreCase))
            {
                target = exeFull;
            }
            else if (packsDir is not null && Directory.Exists(packsDir) && PackExtensions.Contains(ext))
            {
                var startIdx = -1;
                for (var i = 0; i < parts.Length - 2; i++)
                {
                    if (parts[i].Equals("content", StringComparison.OrdinalIgnoreCase)
                        && parts[i + 1].Equals("paks", StringComparison.OrdinalIgnoreCase))
                    {
                        startIdx = i + 2;
                        break;
                    }
                }
                target = startIdx >= 0
                    ? Path.Combine(new[] { packsDir }.Concat(parts.Skip(startIdx)).ToArray())
                    : Path.Combine(packsDir, fileName);
            }
            else
            {
                throw new EclipseModException("layout", $"Archivo no esperado en el paquete: {norm}");
            }

            var rel = Path.GetRelativePath(rootFull, target).Replace('\\', '/');
            SafePath(rootFull, rel);
            if (!result.TryAdd(rel, member))
            {
                throw new EclipseModException("layout");
            }
        }

        if (result.Count == 0)
        {
            throw new EclipseModException("layout");
        }
        if (exeFull is not null && !result.ContainsKey(Path.GetRelativePath(rootFull, exeFull).Replace('\\', '/')))
        {
            throw new EclipseModException("layout");
        }
        if (exeFull is null && result.Count != 3)
        {
            throw new EclipseModException("layout");
        }

        return result;
    }

    private static List<string> ListArchiveMembers(string archivePath)
    {
        var ext = Path.GetExtension(archivePath).ToLowerInvariant();
        if (ext == ".zip")
        {
            using var zip = ZipFile.OpenRead(archivePath);
            return zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).Select(e => e.FullName).ToList();
        }

        if (ext == ".rar")
        {
            if (FindUnRar() is { } unrar)
            {
                var (code, output, err) = RunTool(unrar, $"lb \"{archivePath}\"");
                if (code == 0)
                {
                    var raw = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.Trim())
                        .Where(s => s.Length > 0 && !s.EndsWith('\\') && !s.EndsWith('/'))
                        .ToList();
                    return FilterOutDirectoryEntries(raw);
                }
                throw new EclipseModException("extract", $"UnRAR falló al leer el archivo: {err}");
            }

            if (FindSystemSevenZip() is { } full7z)
            {
                return ListWithSevenZip(full7z, archivePath);
            }

            if (FindTar() is { } tar)
            {
                var (code, output, err) = RunTool(tar, $"-tf \"{archivePath}\"");
                if (code == 0)
                {
                    var raw = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => s.Trim())
                        .Where(s => s.Length > 0 && !s.EndsWith('/'))
                        .ToList();
                    return FilterOutDirectoryEntries(raw);
                }
                throw new EclipseModException("extract", $"tar.exe falló al leer el .rar: {err}");
            }

            throw new EclipseModException("extract", "No se encontró UnRAR, 7-Zip ni tar.exe para leer archivos .rar.");
        }

        var sevenZip = FindSevenZip() ?? throw new EclipseModException("extract", "No se encontró 7-Zip (7za.exe).");
        return ListWithSevenZip(sevenZip, archivePath);
    }

    /// <summary>
    /// UnRAR 'lb' and bsdtar '-tf' list directory entries inside .rar archives without trailing slashes.
    /// Remove any entry that is a parent folder of another entry (or a bare folder with no extension).
    /// </summary>
    private static List<string> FilterOutDirectoryEntries(List<string> raw)
    {
        var normalized = raw.Select(p => p.Replace('\\', '/').TrimEnd('/')).ToList();
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in normalized)
        {
            var slash = path.LastIndexOf('/');
            while (slash > 0)
            {
                var parent = path.Substring(0, slash);
                dirs.Add(parent);
                slash = parent.LastIndexOf('/');
            }
        }

        var files = new List<string>();
        for (var i = 0; i < raw.Count; i++)
        {
            var norm = normalized[i];
            if (dirs.Contains(norm)) continue;
            var fileName = norm.Contains('/') ? norm.Substring(norm.LastIndexOf('/') + 1) : norm;
            if (!fileName.Contains('.')) continue; // Empty directory entry with no extension
            files.Add(raw[i]);
        }
        return files;
    }

    private static List<string> ListWithSevenZip(string exePath, string archivePath)
    {
        var (code, output, err) = RunTool(exePath, $"l -slt -ba \"{archivePath}\"");
        if (code != 0) throw new EclipseModException("extract", $"7-Zip falló al listar el archivo: {err}");

        var list = new List<string>();
        string? currentPath = null;
        var isFolder = false;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                if (!string.IsNullOrEmpty(currentPath) && !isFolder) list.Add(currentPath);
                currentPath = null;
                isFolder = false;
            }
            else if (line.StartsWith("Path = ", StringComparison.Ordinal))
            {
                currentPath = line.Substring(7);
            }
            else if (line.Equals("Folder = +", StringComparison.Ordinal))
            {
                isFolder = true;
            }
        }
        if (!string.IsNullOrEmpty(currentPath) && !isFolder) list.Add(currentPath);
        return list;
    }

    private static void ExtractMappedFiles(string archivePath, Dictionary<string, string> mapping, string payloadDir)
    {
        var ext = Path.GetExtension(archivePath).ToLowerInvariant();
        if (ext == ".zip")
        {
            using var zip = ZipFile.OpenRead(archivePath);
            var lookup = zip.Entries.ToDictionary(e => e.FullName.Replace('\\', '/'), e => e, StringComparer.OrdinalIgnoreCase);
            foreach (var (rel, member) in mapping)
            {
                if (!lookup.TryGetValue(member.Replace('\\', '/'), out var entry))
                {
                    throw new EclipseModException("layout", $"No se encontró '{member}' dentro del .zip.");
                }
                var dest = Path.Combine(payloadDir, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, overwrite: true);
            }
            return;
        }

        var extractTmp = Path.Combine(payloadDir, ".raw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extractTmp);
        try
        {
            if (ext == ".rar")
            {
                if (FindUnRar() is { } unrar)
                {
                    var memberArgs = string.Join(" ", mapping.Values.Select(m => $"\"{m.Replace('/', '\\')}\""));
                    var (code, _, err) = RunTool(unrar, $"x -y -idq \"{archivePath}\" {memberArgs} \"{extractTmp}\\\"");
                    if (code != 0)
                    {
                        // Fallback: extract full archive if selective path syntax differed
                        var (codeAll, _, errAll) = RunTool(unrar, $"x -y -idq \"{archivePath}\" \"{extractTmp}\\\"");
                        if (codeAll != 0) throw new EclipseModException("extract", $"UnRAR falló al extraer: {errAll}");
                    }
                }
                else if (FindSystemSevenZip() is { } full7z)
                {
                    var memberArgs = string.Join(" ", mapping.Values.Select(m => $"\"{m.Replace('/', '\\')}\""));
                    var (code, _, err) = RunTool(full7z, $"x -y -o\"{extractTmp}\" \"{archivePath}\" {memberArgs}");
                    if (code != 0) throw new EclipseModException("extract", $"7-Zip falló al extraer el .rar: {err}");
                }
                else if (FindTar() is { } tar)
                {
                    var (code, _, err) = RunTool(tar, $"-xf \"{archivePath}\" -C \"{extractTmp}\"");
                    if (code != 0) throw new EclipseModException("extract", $"tar.exe falló al extraer el .rar: {err}");
                }
                else
                {
                    throw new EclipseModException("extract", "No se encontró UnRAR, 7-Zip ni tar.exe para extraer archivos .rar.");
                }
            }
            else
            {
                var sevenZip = FindSevenZip() ?? throw new EclipseModException("extract", "No se encontró 7-Zip (7za.exe).");
                var memberArgs = string.Join(" ", mapping.Values.Select(m => $"\"{m.Replace('/', '\\')}\""));
                var (code, _, err) = RunTool(sevenZip, $"x -y -o\"{extractTmp}\" \"{archivePath}\" {memberArgs}");
                if (code != 0) throw new EclipseModException("extract", $"7-Zip falló al extraer: {err}");
            }

            foreach (var (rel, member) in mapping)
            {
                var src = Path.Combine(extractTmp, member.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar));
                if (!File.Exists(src))
                {
                    throw new EclipseModException("layout", $"No se encontró '{member}' tras extraer el archivo.");
                }
                var dest = Path.Combine(payloadDir, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Move(src, dest, overwrite: true);
            }
        }
        finally
        {
            try { if (Directory.Exists(extractTmp)) Directory.Delete(extractTmp, recursive: true); } catch { }
        }
    }

    private static (int ExitCode, string StdOut, string StdErr) RunTool(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = Process.Start(psi) ?? throw new EclipseModException("extract", $"No se pudo iniciar {Path.GetFileName(exe)}.");
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        var stderrTask = proc.StandardError.ReadToEndAsync();
        proc.WaitForExit(180000);
        return (proc.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    private static string? FindUnRar()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinRAR", "UnRAR.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "WinRAR", "UnRAR.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindSystemSevenZip()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "7-Zip", "7z.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindTar()
    {
        var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        return File.Exists(tar) ? tar : null;
    }

    private static string? FindSevenZip()
    {
        var baseDir = AppContext.BaseDirectory;
        var bundled = Path.Combine(baseDir, "7-Zip", "7za.exe");
        if (File.Exists(bundled)) return bundled;
        return FindSystemSevenZip();
    }

    private static bool IsGameRunning(string rootFull, Func<IReadOnlyList<string>> runningImages)
    {
        try
        {
            var prefix = rootFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return runningImages().Any(img => img.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private static string SafePath(string rootFull, string relative)
    {
        if (Path.IsPathRooted(relative)) throw new EclipseModException("layout");
        var combined = Path.GetFullPath(Path.Combine(rootFull, relative.Replace('/', Path.DirectorySeparatorChar)));
        var rootWithSep = rootFull.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase) && !combined.Equals(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            throw new EclipseModException("layout");
        }
        return combined;
    }

    private static long[] ComputeStamp(string path)
    {
        var info = new FileInfo(path);
        return new[] { info.Length, info.LastWriteTimeUtc.Ticks };
    }

    private static bool MatchesStamp(string path, long[]? stamp)
    {
        if (stamp is not { Length: >= 2 } || !File.Exists(path)) return false;
        var current = ComputeStamp(path);
        return current[0] == stamp[0] && current[1] == stamp[1];
    }

    private static string Sha256File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static Dictionary<string, EclipseRecipe> LoadCatalog()
    {
        using var stream = typeof(EclipseModService).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return new(StringComparer.Ordinal);
        return JsonSerializer.Deserialize<Dictionary<string, EclipseRecipe>>(stream, JsonOpts)
            ?? new(StringComparer.Ordinal);
    }

    private sealed class EclipseRecipe
    {
        [JsonPropertyName("page")] public string? Page { get; set; }
        [JsonPropertyName("file_id")] public int FileId { get; set; }
        [JsonPropertyName("build")] public long Build { get; set; }
        [JsonPropertyName("project")] public string? Project { get; set; }
        [JsonPropertyName("exe")] public string? Exe { get; set; }
        [JsonPropertyName("standard_variant")] public bool? StandardVariant { get; set; }
        [JsonPropertyName("packs_only_builds")] public string[]? PacksOnlyBuilds { get; set; }
        [JsonPropertyName("download_url")] public string? DownloadUrl { get; set; }
        [JsonPropertyName("sha256")] public string? Sha256 { get; set; }
        [JsonPropertyName("package_root")] public string? PackageRoot { get; set; }
        [JsonPropertyName("anchor")] public string? Anchor { get; set; }
        [JsonPropertyName("files")] public string[]? Files { get; set; }
    }

    private sealed class EclipseReceipt
    {
        public string Root { get; set; } = "";
        public string Build { get; set; } = "";
        public bool Complete { get; set; }
        public Dictionary<string, EclipseFileRecord> Files { get; set; } = new();
        public List<string> Dirs { get; set; } = new();
    }

    private sealed class EclipseFileRecord
    {
        public string Backup { get; set; } = "";
        public string? Original { get; set; }
        public string Mod { get; set; } = "";
        public long[]? Stamp { get; set; }
    }
}
