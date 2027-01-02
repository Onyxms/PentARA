using System.Text.Json;
using Brutal.Numerics;
using HarmonyLib;
using KSA;

namespace PentARA;

// Lasting contamination: the ground round a pentaborane explosion stays poisonous long after the cloud has gone.
// Worst at ground zero, weaker further out, and fading until the site is safe again. Off until switched on in the menu.
//
// Sites and the kittens' lifetime exposure are kept with the save, in a small file of the mod's own inside the save's
// folder (PentARA.json). The game's own save files are not touched, and a save still loads without the mod.
public partial class Mod
{
    private static bool ContaminationEnabled = false;
    private static double ContaminationHours = 24;          // game hours until a site is safe again
    private static double ContaminationKillSeconds = 60;    // seconds to kill a kitten standing on a fresh ground zero
    private static double ContaminationRadiusScale = 1.0;   // size of a site compared with the explosion's cloud
    private const int MaxSites = 64;
    private const string SidecarName = "PentARA.json";

    private sealed class Site
    {
        public Celestial Parent = null!;
        public double3 PosCcf;      // fixed to the ground
        public double3 EndCcf;      // the other end of a trail; the same place for an explosion
        public double Peak = 1;
        public Blot[]? Blots;      // where it is drawn (ORIMod.Ground.cs)
        public double Length => (EndCcf - PosCcf).Length();
        public double Radius;
        public double Born;         // game time
        public double Strength(double now) => Peak * Math.Clamp(1 - (now - Born) / Math.Max(ContaminationHours * 3600, 1), 0, 1);
    }

    private static readonly List<Site> _sites = new();

    // After an explosion that released a cloud of this size
    private static void Contaminate(Vehicle vehicle, double cloudRadius)
    {
        if (!ContaminationEnabled || vehicle.Parent is not Celestial parent) return;
        var altitude = vehicle.GetRadarAltitude();
        if (!(altitude < cloudRadius)) return;   // too high up for the poison to reach the ground

        var posCcf = vehicle.GetPositionCci().Transform(parent.GetCci2Ccf());
        var now = Universe.GetElapsedSeconds();
        var radius = Math.Max(cloudRadius * ContaminationRadiusScale, 1);
        lock (_sites)
        {
            // several explosions on one spot make one site: the larger size, fresh again
            foreach (var s in _sites)
            {
                if (s.Peak < 1 || !ReferenceEquals(s.Parent, parent) || (s.PosCcf - posCcf).Length() > Math.Max(s.Radius, radius) * 0.25) continue;
                s.Radius = Math.Max(s.Radius, radius);
                s.Blots = null;
                s.Born = now;
                return;
            }
            if (_sites.Count >= MaxSites) _sites.RemoveAt(0);   // the oldest
            _sites.Add(new Site { Parent = parent, PosCcf = posCcf, EndCcf = posCcf, Radius = radius, Born = now });
        }
        Log($"ground contaminated at {vehicle.Id} (radius {radius:F0} m, for {ContaminationHours:F1} h)");
    }

    private static void AgeSites(double now)
    {
        lock (_sites)
            for (var i = _sites.Count - 1; i >= 0; i--)
                if (_sites[i].Strength(now) <= 0) _sites.RemoveAt(i);
    }

    // How strongly the worst site reaches this kitten, 0 to 1
    private static double SiteRate(KittenEva kitten, double now)
    {
        if (!ContaminationEnabled) return 0;
        var worst = 0.0;
        lock (_sites)
        {
            if (_sites.Count == 0) return 0;
            var kittenCci = kitten.GetPositionCci();
            foreach (var s in _sites)
            {
                if (!ReferenceEquals(kitten.Parent, s.Parent)) continue;
                var d = FromSegment(kittenCci.Transform(s.Parent.GetCci2Ccf()), s.PosCcf, s.EndCcf);
                if (d < s.Radius) worst = Math.Max(worst, s.Strength(now) * (1 - d / s.Radius));
            }
        }
        return worst;
    }

    // ---------------------------------------------------------------- kept with the save

    private sealed record SavedSite(string Body, double X, double Y, double Z, double Radius, double Born, double Peak = 1, double[]? End = null);
    private sealed record SavedState(int Format, List<SavedSite> Sites, Dictionary<string, double> LifetimeDoses, List<string>? Wreckage = null, List<string>? Dropped = null,
        Dictionary<string, double>? Doses = null, List<SavedLeak>? Leaks = null);
    private sealed record SavedLeak(string Vehicle, string Part, double KgPerSecond, double Started, double InAir, double FireAfter, int Index = -1, double? Angle = null, double Along = 0, string? Why = null);   // Part is the tank type, Index tells two alike apart

    private static string? _loadedSaveFolder;   // set just before the game applies a save, read by ForgetWorld

    private static void InstallSavePatches(Harmony harmony)
    {
        Patch(harmony, typeof(UncompressedSave), "Write", null, nameof(SaveWrittenPostfix), "save data patch");
        Patch(harmony, typeof(UncompressedSave), "ApplyLoaded", nameof(SaveApplyPrefix), null, "save data load patch");
    }

    private static SavedState StateNow()
    {
        List<string> wreckage = NamesOf(_wreckage), dropped = NamesOf(_dropped);
        lock (_sites)
            return new SavedState(1,
                    _sites.Select(s => new SavedSite(s.Parent.Id, s.PosCcf.X, s.PosCcf.Y, s.PosCcf.Z, s.Radius, s.Born, s.Peak, s.Length > 0 ? new[] { s.EndCcf.X, s.EndCcf.Y, s.EndCcf.Z } : null)).ToList(),
                    new Dictionary<string, double>(_lifetime), wreckage, dropped, ExposureLevelsMatter ? new Dictionary<string, double>(_savedDoses) : null, SavedLeaks());
    }

    // For films, which go back in time without a save: what a save would keep, as text, and what the next loaded world starts with
    private static string? _stateToLoad;
    internal static string PackState() => JsonSerializer.Serialize(StateNow(), BridgeJson);
    internal static void UnpackState(string? state) => _stateToLoad = state;
    internal static int AddLeaks(string state) => JsonSerializer.Deserialize<SavedState>(state, BridgeJson) is { } s ? RestoreLeaks(s.Leaks) : 0;

    private static void SaveWrittenPostfix(UncompressedSave __instance, bool __result)
    {
        if (!__result) return;
        try
        {
            var folder = __instance.Directory?.FullName;
            if (folder == null || !Directory.Exists(folder)) return;
            var state = StateNow();
            List<string> wreckage = state.Wreckage!, dropped = state.Dropped!;
            var path = Path.Combine(folder, SidecarName);
            if (state.Sites.Count == 0 && state.LifetimeDoses.Count == 0 && state.Leaks is not { Count: > 0 } && wreckage.Count == 0 && dropped.Count == 0 && (!ExposureLevelsMatter || _savedDoses.IsEmpty)) { File.Delete(path); return; }   // nothing to keep
            File.WriteAllText(path, JsonSerializer.Serialize(state, BridgeJson));
            Log($"saved {state.Sites.Count} contaminated site(s), {state.Leaks?.Count ?? 0} leak(s), {state.LifetimeDoses.Count} exposure record(s) and {wreckage.Count} broken-off piece(s) with '{__instance.Id}'");
        }
        catch (Exception e) { Log($"could not add to the save: {e.Message}"); }
    }

    private static void RememberNamed(HashSet<Vehicle> list, List<string>? names)
    {
        if (names is not { Count: > 0 }) return;
        var wanted = new HashSet<string>(names);
        foreach (var a in Universe.CurrentSystem!.All.UnsafeAsList()) if (a is Vehicle v && wanted.Contains(v.Id)) Remember(list, v);
    }

    private static void SaveApplyPrefix(UncompressedSave __instance) => _loadedSaveFolder = __instance.Directory?.FullName;

    private static void ReadSaveData()
    {
        var folder = _loadedSaveFolder;
        _loadedSaveFolder = null;
        var text = _stateToLoad;
        _stateToLoad = null;
        if (folder == null && text == null) return;
        try
        {
            if (folder != null)
            {
                var path = Path.Combine(folder, SidecarName);
                text = File.Exists(path) ? File.ReadAllText(path) : null;
            }
            if (text == null || JsonSerializer.Deserialize<SavedState>(text, BridgeJson) is not { } state) return;

            var bodies = new Dictionary<string, Celestial>();
            foreach (var a in Universe.CurrentSystem!.All.UnsafeAsList()) if (a is Celestial c) bodies[c.Id] = c;
            lock (_sites)
                foreach (var s in state.Sites ?? new())
                    if (s?.Body != null && s.Radius > 0 && s.Born <= Universe.GetElapsedSeconds() && bodies.TryGetValue(s.Body, out var body) && _sites.Count < MaxSites)
                        _sites.Add(new Site { Parent = body, PosCcf = new double3(s.X, s.Y, s.Z), EndCcf = s.End is { Length: 3 } e ? new double3(e[0], e[1], e[2]) : new double3(s.X, s.Y, s.Z), Radius = s.Radius, Born = s.Born, Peak = s.Peak > 0 ? s.Peak : 1 });
            RememberNamed(_wreckage, state.Wreckage);
            RememberNamed(_dropped, state.Dropped);
            if (ExposureLevelsMatter) foreach (var kv in state.Doses ?? new()) _dosesToRestore[kv.Key] = kv.Value;
            foreach (var kv in state.LifetimeDoses ?? new()) if (kv.Value is > 0 and < 1e6) _lifetime[kv.Key] = kv.Value;
            var leaks = RestoreLeaks(state.Leaks);
            Log($"loaded {_sites.Count} contaminated site(s), {_lifetime.Count} exposure record(s) and {leaks} leak(s)");
        }
        catch (Exception e) { Log($"could not read {SidecarName}: {e.Message}"); }
    }
}
