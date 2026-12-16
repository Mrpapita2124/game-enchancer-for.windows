using System.Globalization;
using System.Reflection;
using System.Xml.Linq;

namespace Escaladores.App;

public static class Localization
{
    private static readonly Dictionary<string, string> Primary;
    private static readonly Dictionary<string, string> Fallback;

    static Localization()
    {
        var culture = CultureInfo.CurrentUICulture;
        var lang = ResolveLanguage(culture);
        Primary = LoadResw(lang);
        Fallback = lang == "en-US" ? Primary : LoadResw("en-US");
    }

    private static string ResolveLanguage(CultureInfo culture)
    {
        var name = culture.Name;
        if (name.StartsWith("es", StringComparison.OrdinalIgnoreCase)) return "es";
        if (name.StartsWith("de", StringComparison.OrdinalIgnoreCase)) return "de";
        if (name.StartsWith("it", StringComparison.OrdinalIgnoreCase)) return "it";
        if (name.StartsWith("pt", StringComparison.OrdinalIgnoreCase)) return "pt-BR";
        if (name.StartsWith("fr", StringComparison.OrdinalIgnoreCase)) return "fr";
        return "en-US";
    }

    private static Dictionary<string, string> LoadResw(string lang)
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        var assembly = typeof(Localization).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith($".{lang}\\Resources.resw", StringComparison.OrdinalIgnoreCase)
                || n.EndsWith($".{lang}.Resources.resw", StringComparison.OrdinalIgnoreCase)
                || n.EndsWith($".{lang}/Resources.resw", StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            return dict;
        }

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return dict;
        }

        var doc = XDocument.Load(stream);
        foreach (var data in doc.Descendants("data"))
        {
            var key = data.Attribute("name")?.Value;
            var val = data.Element("value")?.Value;
            if (!string.IsNullOrEmpty(key) && val is not null)
            {
                dict[key] = val;
            }
        }

        return dict;
    }

    public static string Get(string key)
    {
        if (Primary.TryGetValue(key, out var val) && !string.IsNullOrEmpty(val))
        {
            return val;
        }

        if (Fallback.TryGetValue(key, out var fb) && !string.IsNullOrEmpty(fb))
        {
            return fb;
        }

        return key;
    }

    public static string Format(string key, params object[] args)
    {
        var template = Get(key);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch
        {
            return template;
        }
    }

    public static string NoticeKey(string key) =>
        "UpscalersNotice" + char.ToUpperInvariant(key[key.LastIndexOf('.') + 1]) + key.Substring(key.LastIndexOf('.') + 2);

    public static string ErrorMessage(string? code)
    {
        var key = code switch
        {
            "ini_managed" => "UpscalersErrIniManaged",
            "ini_key" => "UpscalersErrIniKey",
            "ini_value" or "image_settings_value" => "UpscalersErrIniValue",
            "anr_reinstall" => "UpscalersErrAnrReinstall",
            "helixsr_fg_reinstall" => "UpscalersErrHelixFgReinstall",
            "helixsr_fg_layout" => "UpscalersErrHelixFgLayout",
            "helixsr_fg_conflict" => "UpscalersErrHelixFgConflict",
            "fg_route_unavailable" => "UpscalersErrFgRoute",
            "ini_changed" or "image_settings_changed" => "UpscalersErrIniChanged",
            "invalid_exe" => "UpscalersErrInvalidExe",
            "foreign_helix" => "UpscalersErrForeignHelix",
            "no_foreign" => "UpscalersErrNoForeign",
            "still_patched" => "UpscalersErrStillPatched",
            "mod_password" => "UpscalersErrModPassword",
            "mod_password_wrong" => "UpscalersErrModPasswordWrong",
            "mod_password_unsupported" => "UpscalersErrModPasswordUnsupported",
            "mod_password_invalid" => "UpscalersErrModPasswordInvalid",
            "mod_name_unsupported" => "UpscalersErrModNameUnsupported",
            "mod_unreadable" or "mod_unsafe_archive" or "mod_too_large" or "mod_too_many_files" or "mod_empty" or "user_file_unreadable" => "UpscalersErrModUnreadable",
            "mod_layout" or "mod_ambiguous_files" => "UpscalersErrModLayout",
            "mod_conflict" => "UpscalersErrModConflict",
            "mod_moved" => "UpscalersErrModMoved",
            "user_file_wrong" => "UpscalersErrUserFileWrong",
            "foreign_backup_pending" => "UpscalersErrForeignBackupPending",
            "cancelled" => "UpscalersErrCancelled",
            "running" => "UpscalersErrRunning",
            "updating" => "UpscalersErrUpdating",
            "update_pending" => "UpscalersErrUpdatePending",
            "busy" => "UpscalersErrBusy",
            "anti_cheat" => "UpscalersErrAntiCheat",
            "protected_folder" => "UpscalersErrProtectedFolder",
            "antivirus" => "UpscalersErrAntivirus",
            "foreign" => "UpscalersErrForeign",
            "recipe_unsupported" => "UpscalersErrRecipeUnsupported",
            "download_failed" or "hash_mismatch" or "size_mismatch" or "unpack_failed" or "unsafe_archive" => "UpscalersErrDownload",
            "no_space" => "UpscalersErrNoSpace",
            "helixsr_no_fsr" => "UpscalersErrHelixNoFsr",
            "helixsr_failed" => "UpscalersErrHelixFailed",
            "helixsr_missing" => "UpscalersErrHelixMissing",
            "install_unverified" => "UpscalersErrInstallUnverified",
            "files_kept" => "UpscalersErrFilesKept",
            "no_exe" => "UpscalersErrNoExe",
            "no_builds" => "UpscalersErrNoBuilds",
            _ => "UpscalersErrGeneric",
        };
        return Get(key);
    }

    public static string FamilyName(string family) => family switch
    {
        "fsr" => "FSR",
        "xess" => "XeSS",
        "dlss" => "DLSS",
        "helixsr" => "HLX",
        _ => family,
    };

    public static string EngineName(string engine) => engine switch
    {
        PanelDeControl.Core.Upscalers.UpscalerEngines.Dll => Get("UpscalersDllMode"),
        PanelDeControl.Core.Upscalers.UpscalerEngines.HelixSr => "HelixSR",
        _ => "OptiScaler",
    };

    public static string InputName(string kind) => kind switch
    {
        "dlss" => "DLSS",
        "helixsr" => "HLX",
        "fsr31" => "FSR 3.1",
        "fsr2" => "FSR 2",
        _ => "XeSS",
    };

    public static string Megabytes(long bytes) =>
        (bytes / 1048576.0).ToString("0.#", CultureInfo.CurrentCulture);
}
