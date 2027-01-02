using System.Reflection;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;
using StarMap.API;

namespace PentARA;

// PentARA's entry in StarMap's Mods menu, its settings window, the exposure panel, and the danger zones drawn in the world.
public partial class Mod
{
    private static bool ShowExposureRadius = false;   // draw the danger zones
    private static bool ShowEditorZones = false;      // the same for the engines of the craft in the vehicle editor
    private static bool ShowExposurePanel = true;     // the small list of exposed kittens, only while somebody is exposed

    private bool _menuOpen;
    private bool _menuAdded;
    private readonly IDisposable? _menuItem;

    // StarMap creates the mod and hands it its services. They are looked up by name instead of being compiled in, so the
    // mod still loads on a StarMap without a Mods menu: only the menu is missing then.
    public Mod(IServiceProvider services)
    {
        try
        {
            var type = AppDomain.CurrentDomain.GetAssemblies()
                                .Select(a => a.GetType("StarMap.API.Services.IModMenuService"))
                                .FirstOrDefault(t => t != null);
            if (type == null || services.GetService(type) is not { } menu) { Log("this StarMap has no Mods menu"); return; }
            _menuItem = type.GetMethod("AddModMenuItem")?.Invoke(menu, new object[] { ModName, (Action)(() => _menuOpen = !_menuOpen) }) as IDisposable;
            _menuAdded = _menuItem != null;
            Log(_menuAdded ? "added to StarMap's Mods menu" : "could not be added to StarMap's Mods menu");
        }
        catch (Exception e) { Log($"mod menu error: {Inner(e).Message}"); }
    }

    private const int MaxGuiErrors = 20;
    private int _guiErrors;   // in a row

    [StarMapAfterGui]
    public void OnAfterGui(double dt)
    {
        if (_guiErrors >= MaxGuiErrors) return;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            LookOn();
            if (Program.IsEditorOpen) { if (ShowEditorZones) DrawEditorZones(); }
            else if (Universe.CurrentSystem != null)
            {
                if (Program.GetMainCamera() is { } camera) DrawContaminatedGround(ImGuiHelper.GetMainOverlayDrawList(), camera, ImGui.GetMainViewport().Pos, Universe.GetElapsedSeconds());
                if (ShowExposureRadius) DrawZones();
                if (SlowLeaksEnabled || DumpEnabled) DrawTankPanel();
                DrawIncident();
            }
            if (_exposure.Count == 0) _exposureClosed = -1;
            if (ShowExposurePanel && _exposure.Count > 0) DrawExposurePanel();
            LiveUpdate();
            if (_menuOpen) DrawMenu();
            GuideUpdate();
            AlarmUpdate();
            _guiErrors = 0;
            _perfDraw.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception e)
        {
            // a vehicle can vanish halfway through a frame, so one error is no reason to stop
            if (++_guiErrors == 1) Log($"interface error: {e}");
            if (_guiErrors == MaxGuiErrors) Log("the interface keeps failing, PentARA's windows are off until the game restarts");
        }
        finally { LookOff(); }
    }

    static partial void LookOn();       // the colours, in ORIMod.Look.cs
    static partial void LookOff();

    // ---------------------------------------------------------------- what the menu (ORIMod.MenuWindow.cs) changes

    private static void SetMessages(bool warnings, bool deaths)
    {
        ExposureWarnings = CriticalWarnings = SmellJokes = warnings;
        DeathMessages = deaths;
        foreach (var name in new[] { nameof(ExposureWarnings), nameof(CriticalWarnings), nameof(SmellJokes), nameof(DeathMessages) }) SettingChanged(name);
    }

    // ---- difficulty presets: each starts from the normal hazards and changes a few. Display choices are left alone.
    private sealed record Preset(string Name, string Help, Dictionary<string, object> Changes);

    private static readonly string[] HazardSettings =
    {
        nameof(DryRun), nameof(DeadlyFireballs), nameof(IgnitionEnabled), nameof(DrainTanks), nameof(FuelAwareExplosions), nameof(Radius), nameof(NearSeconds),
        nameof(FarSeconds), nameof(RecoverRate), nameof(CloudKillSeconds), nameof(CookOffSeconds), nameof(DirectionalExhaust),
        nameof(ContaminationEnabled), nameof(ContaminationHours), nameof(ContaminationKillSeconds), nameof(SuitProtectionEnabled),
        nameof(SuitProtection), nameof(LifetimeExposureEnabled),
        nameof(ExposureLevelsMatter), nameof(ContaminationTrails), nameof(LifetimeEffect), nameof(LifetimeFadeDays),
        nameof(SlowLeakChance), nameof(SlowLeakMinutes), nameof(SlowLeakFireSeconds), nameof(SlowLeakRepairSeconds), nameof(HardLandingSpeed),
        nameof(DumpFireSeconds), nameof(BlastStrength), nameof(ElectricityEnabled),
    };

    private static readonly Preset[] Presets =
    {
        new("Relaxed", DevVersion ? "Smaller danger zone, slower poisoning, suits help, and more time to get away from a fire." : "Smaller danger zone, slower poisoning, fewer leaks, weaker blasts, and more time to get away from a fire.", new()
        {
            [nameof(Radius)] = 60.0, [nameof(NearSeconds)] = 6.0, [nameof(FarSeconds)] = 40.0, [nameof(RecoverRate)] = 0.2,
            [nameof(CloudKillSeconds)] = 6.0, [nameof(CookOffSeconds)] = 15.0, [nameof(SuitProtectionEnabled)] = true,
            [nameof(SlowLeakChance)] = 0.3, [nameof(SlowLeakMinutes)] = 6.0, [nameof(SlowLeakFireSeconds)] = 45.0, [nameof(SlowLeakRepairSeconds)] = 5.0,
            [nameof(HardLandingSpeed)] = 8.0, [nameof(DumpFireSeconds)] = 20.0, [nameof(BlastStrength)] = 0.6,
            [nameof(ContaminationHours)] = 6.0, [nameof(ContaminationKillSeconds)] = 120.0, [nameof(LifetimeFadeDays)] = 30.0,      // only when switched on
        }),
        new("Normal", "PentARA as it comes.", new()),
        new("Realistic", DevVersion ? "Larger danger zone, poison works twice as fast and wears off slowly. Danger follows the plume, explosions and exhaust leave the ground poisonous for three days, kittens recover slowly, exposure adds up over a kitten's life, and engines need battery power."
                                     : "Larger danger zone, poison works twice as fast and wears off slowly. Tanks leak more easily, leaks catch fire sooner, and engines need battery power.", new()
        {
            [nameof(DirectionalExhaust)] = true, [nameof(ContaminationEnabled)] = true, [nameof(LifetimeExposureEnabled)] = true,
            [nameof(Radius)] = 150.0, [nameof(NearSeconds)] = 1.0, [nameof(FarSeconds)] = 8.0, [nameof(CloudKillSeconds)] = 1.0,
            [nameof(RecoverRate)] = 0.03,
            [nameof(SlowLeakChance)] = 0.8, [nameof(SlowLeakFireSeconds)] = 12.0, [nameof(SlowLeakRepairSeconds)] = 12.0, [nameof(HardLandingSpeed)] = 5.0,
            [nameof(DumpFireSeconds)] = 6.0, [nameof(ElectricityEnabled)] = true,
            [nameof(ExposureLevelsMatter)] = true, [nameof(ContaminationTrails)] = true,
            [nameof(ContaminationHours)] = 72.0, [nameof(ContaminationKillSeconds)] = 30.0,      // three days; out of a big crater a kitten has to run
        }),
    };

    private static void ApplyPreset(Preset preset)
    {
        foreach (var name in HazardSettings)
        {
            if (SettingField(name) is not { } field || !_defaults.TryGetValue(name, out var value)) continue;
            field.SetValue(null, preset.Changes.TryGetValue(name, out var changed) ? changed : value);
            SettingChanged(name);
        }
        Log($"preset: {preset.Name}");
    }

    // Coloured text. Not ImGui.TextColored: that one reads a % as a formatting code, and "5% Safe" then crashes the game.
    private static void PlainText(string text, float4? color = null)
    {
        if (color is { } c) ImGui.PushStyleColor(ImGuiCol.Text, c);
        ImGui.Text(text);
        if (color != null) ImGui.PopStyleColor();
    }

    // ---------------------------------------------------------------- exposure panel

    private static float4 WarningColor = new(1f, 0.85f, 0.25f, 1f);
    private static float4 CriticalColor = new(1f, 0.35f, 0.25f, 1f);
    private static float4 SafeColor = new(0.65f, 0.95f, 0.55f, 1f);

    // Closed by the player: it stays away until it gets worse, so another kitten is in danger or one of them is in more of it
    private static int _exposureClosed = -1;
    private int Danger() { var sum = 0; foreach (var (_, dose) in _exposure) sum += 1 + 10 * (int)LevelOf(dose); return sum; }

    private void DrawExposurePanel()
    {
        if (_exposureClosed >= 0 && Danger() is var now)
        {
            if (now <= _exposureClosed) { _exposureClosed = now; return; }
            _exposureClosed = -1;
        }
        var screen = ImGui.GetMainViewport();
        var open = true;
        if (_exposureFrame.Begin(ref open, screen.Pos + new float2(screen.Size.X - Math.Max(330, ImGui.GetFontSize() * 24), screen.Size.Y * 0.4f), false, _tankFrame))   // clear of the instruments
        {
            if (_panelTick != _tick) FillPanel();
            foreach (var (text, color) in _panelLines) PlainText(text, color);
            SmallWindow.End();
        }
        if (!open) _exposureClosed = Danger();
    }

    private readonly List<(string Text, float4 Color)> _panelLines = new();
    private long _panelTick = -1;

    // The doses only change when the poison check runs, so the lines are made then and not every frame
    private void FillPanel()
    {
        _panelTick = _tick;
        _panelLines.Clear();
        foreach (var (id, dose) in _exposure.OrderByDescending(kv => kv.Value).Take(8))
        {
            var level = LevelOf(dose);
            var color = level >= ExposureLevel.Critical ? CriticalColor : level == ExposureLevel.Warning ? WarningColor : SafeColor;
            _panelLines.Add(($"{id}: {Math.Min(dose, 1) * 100:F0}% {level}{Outlook(id, dose)}", color));
        }
    }

    // ---------------------------------------------------------------- danger zones

    private const int ZoneSegments = 72;
    private const double MaxZoneDistance = 200000;   // metres from the camera
    private readonly float2[] _zonePoints = new float2[ZoneSegments + 1];
    private readonly List<ToxicNozzle> _drawNozzles = new();

    private void DrawZones()
    {
        var camera = Program.GetMainCamera();
        if (camera == null) return;
        var list = ImGuiHelper.GetMainOverlayDrawList();
        var corner = ImGui.GetMainViewport().Pos;

        foreach (var v in _vehicles)
        {
            if (v.IsDisposed || !_pentaVehicles.Contains(v.Id)) continue;
            if (camera.EclToEgo(v.GetPositionEcl()).Length() > MaxZoneDistance) continue;   // a speck from here
            _drawNozzles.Clear();
            PentaboraneNozzles(v, true, _drawNozzles);
            var firing = _drawNozzles.Count > 0;
            if (!firing) PentaboraneNozzles(v, false, _drawNozzles);
            if (_drawNozzles.Count == 0) continue;   // only tanks
            // the large zone once, round all the engines; the small one round each of them
            for (var i = 0; i < _drawNozzles.Count; i++) _drawNozzles[i] = _drawNozzles[i] with { Position = camera.EclToEgo(_drawNozzles[i].Position) };
            DrawClusterEgo(list, camera, corner, _drawNozzles, Radius, firing ? NozzleFiring : NozzleIdle);
            if (firing) DrawEachEngine(list, camera, corner, _drawNozzles);
        }
        foreach (var c in _clouds) DrawGroundZone(list, camera, corner, c.Parent, c.PosCcf, c.Radius, CloudZone);
        if (ContaminationEnabled)
            lock (_sites)
                foreach (var s in _sites) DrawGroundZone(list, camera, corner, s.Parent, s.PosCcf, s.Radius, SiteZone);
    }

    // The same zones round the engines of the craft being built. From this close the big circle is mostly off the screen,
    // so every engine also says in words how far to stay away.
    private void DrawEditorZones()
    {
        if (Program.Editor?.EditingSpace is not { Parts: { } parts } space) return;
        var camera = Program.GetMainCamera();
        if (camera == null) return;
        var list = ImGuiHelper.GetMainOverlayDrawList();
        var corner = ImGui.GetMainViewport().Pos;
        var asmb2Ego = space.GetMatrixAsmb2Ego(camera);

        _drawNozzles.Clear();   // here relative to the camera
        foreach (var m in parts.RocketNozzles.ModulesAndAllStates)
        {
            var nozzle = m.Module;
            if (nozzle.Parent is not { } part || !IsPentaboraneReaction(nozzle.Core?.Reaction)) continue;
            var toEgo = part.MatrixAsmb2VehicleAsmb * asmb2Ego;
            var place = double3.Unpack(in nozzle.LocationAsmb, 0);
            var at = place.Transform(toEgo);
            var exhaust = (place + double3.Unpack(in nozzle.ExhaustDirectionAsmb, 0)).Transform(toEgo) - at;
            if (exhaust.Length() < 1e-6) continue;
            _drawNozzles.Add(new ToxicNozzle(at, exhaust / exhaust.Length(), Engine: part.FullPart));
        }
        if (_drawNozzles.Count == 0) return;

        // as in flight: the large zone once, round all the engines; the small one round each of them
        var center = DrawClusterEgo(list, camera, corner, _drawNozzles, Radius, NozzleIdle);
        DrawEachEngine(list, camera, corner, _drawNozzles);
        // over the top of the small outline: beside the engines it ends up behind the Engineering panel
        var reach = 0.0;
        foreach (var n in _drawNozzles) reach = Math.Max(reach, n.Reach);
        var middle = camera.EgoToScreen(center, true);
        var side = double3.Cross(center, Math.Abs(center.X) < Math.Abs(center.Y) ? new double3(1, 0, 0) : new double3(0, 1, 0));
        var edge = camera.EgoToScreen(center + side / side.Length() * (InstantRadius * reach), true) - middle;
        var up = Math.Min(MathF.Sqrt(edge.X * edge.X + edge.Y * edge.Y), ImGui.GetMainViewport().Size.Y / 4);
        var text = $"Keep kittens {Radius * reach * ReachFactor(1):F0} m away while it fires";
        var spot = corner + middle - new float2(ImGui.CalcTextSize(text).X / 2, up + 22);
        if (!float.IsNaN(spot.X) && !float.IsNaN(spot.Y)) Label(list, spot, NozzleIdle, text);
    }

    private readonly HashSet<Part> _drawnEngines = new(ReferenceEqualityComparer.Instance);

    // The small zone of every engine, in its real shape (positions relative to the camera). An engine can have several nozzles, such as
    // the turbine exhaust beside the main one, and gets one zone. The distance is written once, or the labels cover each other.
    private void DrawEachEngine(ImDrawListPtr list, Camera camera, float2 corner, List<ToxicNozzle> nozzles)
    {
        _drawnEngines.Clear();
        var labelled = double.NaN;
        foreach (var n in nozzles)
        {
            if (n.Engine != null && !_drawnEngines.Add(n.Engine)) continue;
            DrawZoneEgo(list, camera, corner, n.Position, n.Exhaust, InstantRadius * n.Reach, NozzleFiring, true, n.Reach != labelled, n.Splash);
            labelled = n.Reach;
        }
        _drawnEngines.Clear();   // hold on to no part that is gone
    }

    // The outline round the zones of several engines (positions relative to the camera), cut through the middle of them
    // along the exhaust. In each direction it goes as far as the engine whose zone reaches furthest that way.
    // Returns the middle of the engines.
    private double3 DrawClusterEgo(ImDrawListPtr list, Camera camera, float2 corner, List<ToxicNozzle> nozzles, double radius, byte4 color)
    {
        var center = double3.Zero;
        var exhaust = double3.Zero;
        foreach (var n in nozzles) { center += n.Position; exhaust += n.Exhaust; }
        center /= nozzles.Count;
        exhaust = exhaust.Length() > 1e-3 ? exhaust / exhaust.Length() : nozzles[0].Exhaust;

        var distance = center.Length();
        if (distance > MaxZoneDistance || distance < 1e-3) return center;
        var toCamera = -center / distance;
        var across = double3.Cross(exhaust, toCamera);
        if (across.Length() < 1e-3) across = Perpendicular(exhaust);   // looking straight down the exhaust
        across /= across.Length();

        var lowest = -1;
        var lowestReach = 0.0;
        for (var i = 0; i <= ZoneSegments; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * i / ZoneSegments);
            var way = exhaust * cos + across * sin;
            double far = 0, reach = 0;
            foreach (var n in nozzles)
            {
                var r = radius * n.Reach * ReachFactor(double3.Dot(way, n.Exhaust), n.Splash);
                far = Math.Max(far, double3.Dot(n.Position - center, way) + r);
                reach = Math.Max(reach, r);
            }
            _zonePoints[i] = corner + camera.EgoToScreen(center + way * far, true);
            if (i < ZoneSegments && !float.IsNaN(_zonePoints[i].X) && (lowest < 0 || _zonePoints[i].Y > _zonePoints[lowest].Y)) { lowest = i; lowestReach = reach; }
        }
        DrawOutline(list, _zonePoints, color);
        if (lowest >= 0) Label(list, _zonePoints[lowest] + new float2(6, -20), color, $"{lowestReach:F0} m");   // how far it reaches from an engine
        return center;
    }

    private static void Label(ImDrawListPtr list, float2 at, byte4 color, string text)
    {
        list.AddText(at + new float2(1, 1), new byte4(0, 0, 0, 200), text);   // a shadow, to stay readable on bright ground
        list.AddText(at, new byte4((byte)Math.Min(255, color.X + 60), (byte)Math.Min(255, color.Y + 60), (byte)Math.Min(255, color.Z + 60), 255), text);   // brighter than the line, or it is lost over forest
    }

    private void DrawGroundZone(ImDrawListPtr list, Camera camera, float2 corner, Celestial parent, double3 posCcf, double radius, byte4 color)
    {
        var offsetCce = posCcf.Transform(parent.GetCcf2Cci()).Transform(parent.GetCci2Cce());
        DrawZone(list, camera, corner, parent.GetPositionEcl() + offsetCce, double3.Zero, radius, color, false);
    }

    // The outline of a danger zone as seen from the camera. For an engine it is cut through the exhaust, so a zone that
    // follows the plume shows its real shape; the same formula the poison check uses decides how far each point is out.
    private void DrawZone(ImDrawListPtr list, Camera camera, float2 corner, double3 center, double3 exhaust, double radius, byte4 color, bool nozzle) =>
        DrawZoneEgo(list, camera, corner, camera.EclToEgo(center), exhaust, radius, color, nozzle);

    // center is relative to the camera here
    private void DrawZoneEgo(ImDrawListPtr list, Camera camera, float2 corner, double3 center, double3 exhaust, double radius, byte4 color, bool nozzle, bool label = true, double splash = 0)
    {
        var toCamera = -center;
        var distance = toCamera.Length();
        if (distance > MaxZoneDistance || distance < 1e-3) return;
        toCamera /= distance;

        var along = nozzle && exhaust.Length() > 0.5 ? exhaust : Perpendicular(toCamera);
        var across = double3.Cross(along, toCamera);
        if (across.Length() < 1e-3) across = Perpendicular(along);   // looking straight down the exhaust
        across /= across.Length();

        for (var i = 0; i <= ZoneSegments; i++)
        {
            var (sin, cos) = Math.SinCos(2 * Math.PI * i / ZoneSegments);
            var r = radius * (nozzle ? ReachFactor(cos, splash) : 1);
            _zonePoints[i] = corner + camera.EgoToScreen(center + along * (cos * r) + across * (sin * r), true);
        }
        DrawOutline(list, _zonePoints, color);

        // how far it reaches, at the lowest point of the outline
        var lowest = -1;
        for (var i = 0; i < ZoneSegments; i++)
            if (!float.IsNaN(_zonePoints[i].X) && (lowest < 0 || _zonePoints[i].Y > _zonePoints[lowest].Y)) lowest = i;
        if (lowest < 0 || !label) return;
        Label(list, _zonePoints[lowest] + new float2(6, -20), color, $"{radius * (nozzle ? ReachFactor(Math.Cos(2 * Math.PI * lowest / ZoneSegments), splash) : 1):F0} m");
    }

    private static double3 Perpendicular(double3 v)
    {
        var p = double3.Cross(v, Math.Abs(v.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0));
        return p / p.Length();
    }
}
