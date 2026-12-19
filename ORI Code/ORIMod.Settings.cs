using System.Globalization;
using System.Reflection;
using System.Text.Json;
using KSA;

namespace PentARA;

// The player's choices from the mod menu (ORIMod.Menu.cs), kept between sessions.
//
// A setting is simply one of the mod's static fields, remembered by name. Only what the player changed in the menu is
// written, so a later release can improve a default without an old file holding it back, and changes made through the
// test bridge still end with the game.
public partial class Mod
{
    private static readonly Dictionary<string, object> _defaults = new();    // every setting's value as shipped
    private static readonly Dictionary<string, object> _chosen = new();      // what the player changed
    private static double _saveSettingsIn = -1;                              // real seconds until the file is written, below 0 = nothing to write

    private static string SettingsPath
    {
        get
        {
            string? folder = null;
            try { folder = KsaReflect.GetStatic("Constants", "DocumentsFolderPath") as string; }   // the game's own folder (or the Borea instance's)
            catch { }
            folder ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), ModName);
            return Path.Combine(folder, "PentARA.settings.json");
        }
    }

    // Unfinished options: only in development versions (built with -p:Dev=true, the version then ends in -dev). In a normal build they are not
    // in the menu, and nothing can switch them on: not a settings file from an older version, a preset or the test bridge.
    private static bool DevVersion => Version.EndsWith("-dev", StringComparison.Ordinal);

    private static readonly string[] ExperimentalSettings =
    {
        nameof(DirectionalExhaust), nameof(ExhaustReach), nameof(ExhaustSideReach), nameof(ExhaustConeDegrees),
        nameof(ContaminationEnabled), nameof(ContaminationHours), nameof(ContaminationKillSeconds), nameof(ContaminationRadiusScale),
        nameof(SuitProtectionEnabled), nameof(SuitProtection), nameof(LifetimeExposureEnabled), nameof(LifetimeEffect),
    };

    private static bool IsSetting(string name) => Tunables.Contains(name) && (DevVersion || !ExperimentalSettings.Contains(name));

    private static FieldInfo? SettingField(string name) =>
        IsSetting(name) ? typeof(Mod).GetField(name, BindingFlags.NonPublic | BindingFlags.Static) : null;

    private static void LoadSettings()
    {
        foreach (var name in Tunables)
            if (SettingField(name)?.GetValue(null) is { } value) _defaults[name] = value;

        try
        {
            var path = SettingsPath;
            if (!File.Exists(path)) return;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var p in document.RootElement.EnumerateObject())
            {
                if (SettingField(p.Name) is not { } field) continue;   // from another version of the mod
                object? value = null;
                if (field.FieldType == typeof(bool) && p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) value = p.Value.GetBoolean();
                else if (field.FieldType == typeof(double) && p.Value.ValueKind == JsonValueKind.Number) value = p.Value.GetDouble();
                if (value == null) { Log($"settings: {p.Name} has the wrong kind of value, default kept"); continue; }
                field.SetValue(null, value);
                _chosen[p.Name] = value;
            }
            Log($"settings: {_chosen.Count} changed from the defaults ({path})");
        }
        catch (Exception e) { Log($"settings could not be read, defaults used: {e.Message}"); }
    }

    // Called by the menu after it changed a field
    private static void SettingChanged(string name)
    {
        if (SettingField(name)?.GetValue(null) is not { } value) return;
        if (_defaults.TryGetValue(name, out var shipped) && shipped.Equals(value)) _chosen.Remove(name);
        else _chosen[name] = value;
        _saveSettingsIn = 1;   // a moment later, so dragging a slider writes once
    }

    private static void ResetSettings()
    {
        foreach (var (name, value) in _defaults) if (name != nameof(GuideSeen)) SettingField(name)?.SetValue(null, value);
        _chosen.Clear();
        _saveSettingsIn = 0;
        SettingChanged(nameof(GuideSeen));   // whoever ticked the guide away does not get it back with a reset
    }

    private static void SettingsUpdate(double dtPlayer)
    {
        if (_saveSettingsIn < 0) return;
        _saveSettingsIn -= dtPlayer;
        if (_saveSettingsIn > 0) return;
        _saveSettingsIn = -1;
        try
        {
            var path = SettingsPath;
            var partial = path + ".part";
            File.WriteAllText(partial, JsonSerializer.Serialize(_chosen, BridgeJson));
            File.Move(partial, path, overwrite: true);
            Log($"settings saved ({_chosen.Count} changed from the defaults)");
        }
        catch (Exception e) { Log($"settings could not be saved: {e.Message}"); }
    }
}
