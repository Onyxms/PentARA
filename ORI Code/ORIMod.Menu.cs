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
            if (ShowExposureRadius && Universe.CurrentSystem != null) DrawZones();
            if (ShowExposurePanel && _exposure.Count > 0) DrawExposurePanel();
            if (_menuOpen) DrawMenu();
            GuideUpdate();
            _guiErrors = 0;
            _perfDraw.Add(System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception e)
        {
            // a vehicle can vanish halfway through a frame, so one error is no reason to stop
            if (++_guiErrors == 1) Log($"interface error: {e}");
            if (_guiErrors == MaxGuiErrors) Log("the interface keeps failing, PentARA's windows are off until the game restarts");
        }
    }

    // ---------------------------------------------------------------- settings window

    private void DrawMenu()
    {
        var screen = ImGui.GetMainViewport();
        var size = new float2(440, Math.Min(600, screen.Size.Y - 120));
        ImGui.SetNextWindowSize(size, ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowPos(screen.Pos + (screen.Size - size) * 0.5f, ImGuiCond.FirstUseEver);   // clear of the instruments
        if (ImGui.Begin("PentARA", ref _menuOpen, ImGuiWindowFlags.None))
        {
            ImGui.SeparatorText("Display");
            Toggle("Show pentaborane exposure radius", nameof(ShowExposureRadius), ref ShowExposureRadius,
                   DevVersion ? "Draws the danger zone of every pentaborane engine, poison cloud and contaminated site."
                              : "Draws the danger zone of every pentaborane engine and poison cloud.");
            ZoneColorChoice();
            Toggle("Exposure panel", nameof(ShowExposurePanel), ref ShowExposurePanel, "Lists exposed kittens while there are any.");

            ImGui.SeparatorText("Messages");
            if (ImGui.Button("All")) SetMessages(true, true);
            ImGui.SetItemTooltip("Warnings and death messages.");
            ImGui.SameLine();
            if (ImGui.Button("Only warnings")) SetMessages(true, false);
            ImGui.SetItemTooltip("Warns you about poisoned kittens, but says nothing when one dies of it.");
            ImGui.SameLine();
            if (ImGui.Button("Only deaths")) SetMessages(false, true);
            ImGui.SetItemTooltip("Only says when a kitten dies of poisoning.");
            ImGui.SameLine();
            if (ImGui.Button("None")) SetMessages(false, false);
            ImGui.SetItemTooltip("No messages. Kittens can still be poisoned and die.");
            Toggle("Exposure warnings", nameof(ExposureWarnings), ref ExposureWarnings, "A kitten has breathed in pentaborane and should move away.");
            Toggle("Critical warnings", nameof(CriticalWarnings), ref CriticalWarnings, "A kitten is close to dying.");
            Toggle("Death messages", nameof(DeathMessages), ref DeathMessages,
                   "A kitten died of pentaborane poisoning. Off: they still die, but nothing on screen says so. Other deaths are always shown.");
            if (DeathMessages)
                Toggle("Special death messages", nameof(SpecialDeathMessages), ref SpecialDeathMessages, "Sometimes replaces the poisoning message with a less serious one.");

            ImGui.SeparatorText("Hazards");
            foreach (var preset in Presets)
            {
                if (preset != Presets[0]) ImGui.SameLine();
                if (ImGui.Button(preset.Name)) ApplyPreset(preset);
                ImGui.SetItemTooltip(preset.Help);
            }
            Toggle("Kittens can die from exposure", nameof(DryRun), ref DryRun, "Off: kittens still get exposed, but nobody dies of it.", inverted: true);
            Toggle("Leaks catch fire in air", nameof(IgnitionEnabled), ref IgnitionEnabled, "Pentaborane ignites by itself on contact with air.");
            Toggle("Ruptured tanks empty", nameof(DrainTanks), ref DrainTanks, "A failed pentaborane tank loses its fuel.");
            Toggle("Match explosions to the fuel", nameof(FuelAwareExplosions), ref FuelAwareExplosions,
                   "Green only where pentaborane was released, and sized by how much. Off: anything on a pentaborane vehicle explodes green.");
            Slider("Exposure radius (m)", nameof(Radius), ref Radius, 10, 500, help: "How far from a firing engine the poison reaches. The further away, the longer it takes to work.");

            ImGui.SeparatorText("Performance");
            Toggle("Clear old debris", nameof(ClearOldDebris), ref ClearOldDebris,
                   "Removes wreckage after a while, for when a lot of it slows the game down. This goes for all debris, not only from pentaborane rockets, and for fairings and panels you drop. Stages with a fuel tank that you separate yourself stay too.\nNever removes kittens, crewed or controllable craft, anything with an engine, RCS thrusters or a docking port, or what a camera follows.");
            if (ClearOldDebris)
            {
                Slider("Debris stays (minutes)", nameof(DebrisMinutes), ref DebrisMinutes, 1, 60, help: "In game time, so it passes faster in time warp.");
            }

            if (DevVersion)
            {
                ImGui.SeparatorText("Experimental");
                Toggle("Exhaust follows the plume", nameof(DirectionalExhaust), ref DirectionalExhaust,
                       "The danger zone reaches further down the exhaust and less to the sides.");
                Toggle("Lasting contamination", nameof(ContaminationEnabled), ref ContaminationEnabled,
                       "Pentaborane explosions near the ground leave it poisonous, worst at ground zero.");
                if (ContaminationEnabled) Slider("Contamination lasts (hours)", nameof(ContaminationHours), ref ContaminationHours, 1, 240, help: "In game time. It fades bit by bit until then.");
                Toggle("Suits protect", nameof(SuitProtectionEnabled), ref SuitProtectionEnabled, "EVA suits keep part of the poison out.");
                if (SuitProtectionEnabled) Slider("Suit protection", nameof(SuitProtection), ref SuitProtection, 0, 0.95f, "%.2f", help: "The share of the poison a suit keeps out. 0.5 is half.");
                Toggle("Lifetime exposure", nameof(LifetimeExposureEnabled), ref LifetimeExposureEnabled, "Every dose makes a kitten more vulnerable to the next.");
            }

            ImGui.Separator();
            if (ImGui.Button("Reset to defaults")) ResetSettings();
            ImGui.SetItemTooltip("Puts every option back to how PentARA comes.");
            ImGui.SameLine();
            if (ImGui.Button("Show the guide")) _guideOpen = true;
            ImGui.SetItemTooltip("The welcome window with the basics of pentaborane.");
            PlainText($"PentARA v{Version}");
        }
        ImGui.End();   // always, also when the window is folded up
    }

    private static void SetMessages(bool warnings, bool deaths)
    {
        ExposureWarnings = CriticalWarnings = warnings;
        DeathMessages = deaths;
        foreach (var name in new[] { nameof(ExposureWarnings), nameof(CriticalWarnings), nameof(DeathMessages) }) SettingChanged(name);
    }

    // ---- difficulty presets: each starts from the normal hazards and changes a few. Display choices are left alone.
    private sealed record Preset(string Name, string Help, Dictionary<string, object> Changes);

    private static readonly string[] HazardSettings =
    {
        nameof(DryRun), nameof(IgnitionEnabled), nameof(DrainTanks), nameof(FuelAwareExplosions), nameof(Radius), nameof(NearSeconds),
        nameof(FarSeconds), nameof(RecoverRate), nameof(CloudKillSeconds), nameof(CookOffSeconds), nameof(DirectionalExhaust),
        nameof(ContaminationEnabled), nameof(ContaminationHours), nameof(ContaminationKillSeconds), nameof(SuitProtectionEnabled),
        nameof(SuitProtection), nameof(LifetimeExposureEnabled),
    };

    private static readonly Preset[] Presets =
    {
        new("Relaxed", DevVersion ? "Smaller danger zone, slower poisoning, suits help, and more time to get away from a fire." : "Smaller danger zone, slower poisoning, and more time to get away from a fire.", new()
        {
            [nameof(Radius)] = 60.0, [nameof(NearSeconds)] = 6.0, [nameof(FarSeconds)] = 40.0, [nameof(RecoverRate)] = 0.2,
            [nameof(CloudKillSeconds)] = 6.0, [nameof(CookOffSeconds)] = 15.0, [nameof(SuitProtectionEnabled)] = true,
        }),
        new("Normal", "PentARA as it comes.", new()),
        new("Realistic", DevVersion ? "Larger danger zone, poison works twice as fast and wears off slowly. Danger follows the plume, explosions contaminate the ground, and exposure adds up over a kitten's life."
                                     : "Larger danger zone, poison works twice as fast, and it takes about three times as long to wear off.", new()
        {
            [nameof(DirectionalExhaust)] = true, [nameof(ContaminationEnabled)] = true, [nameof(LifetimeExposureEnabled)] = true,
            [nameof(Radius)] = 150.0, [nameof(NearSeconds)] = 1.0, [nameof(FarSeconds)] = 8.0, [nameof(CloudKillSeconds)] = 1.0,
            [nameof(RecoverRate)] = 0.03,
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

    private static void Toggle(string label, string name, ref bool value, string help, bool inverted = false)
    {
        var shown = inverted ? !value : value;
        if (ImGui.Checkbox(label, ref shown))
        {
            value = inverted ? !shown : shown;
            SettingChanged(name);
        }
        ImGui.SetItemTooltip(help);
        HelpMark(help);
    }

    // A small (?) that says there is an explanation to read
    private static void HelpMark(string help)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (!ImGui.BeginItemTooltip()) return;
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 26);
        ImGui.Text(help);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static void Slider(string label, string name, ref double value, float from, float to, string format = "%.0f", string? help = null)
    {
        var shown = (float)value;
        ImGui.SetNextItemWidth(150);
        if (ImGui.SliderFloat(label, ref shown, from, to, format, ImGuiSliderFlags.AlwaysClamp))
        {
            value = shown;
            SettingChanged(name);
        }
        if (help != null) HelpMark(help);
    }

    // ---------------------------------------------------------------- exposure panel

    private static readonly float4 WarningColor = new(1f, 0.85f, 0.25f, 1f);
    private static readonly float4 CriticalColor = new(1f, 0.35f, 0.25f, 1f);
    private static readonly float4 SafeColor = new(0.65f, 0.95f, 0.55f, 1f);

    private void DrawExposurePanel()
    {
        var screen = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(screen.Pos + new float2(screen.Size.X - Math.Max(330, ImGui.GetFontSize() * 24), screen.Size.Y * 0.4f), ImGuiCond.FirstUseEver);   // clear of the instruments
        if (ImGui.Begin("Pentaborane exposure", ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing))
        {
            ImGui.Dummy(new float2(ImGui.GetFontSize() * 14, 0));   // wide enough for the title; the window only fits itself to what is inside it
            if (_panelTick != _tick) FillPanel();
            foreach (var (text, color) in _panelLines) PlainText(text, color);
        }
        ImGui.End();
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
            _panelLines.Add(($"{id}: {Math.Min(dose, 1) * 100:F0}% {level}", color));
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
    private void DrawZoneEgo(ImDrawListPtr list, Camera camera, float2 corner, double3 center, double3 exhaust, double radius, byte4 color, bool nozzle, bool label = true)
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
            var r = radius * (nozzle ? ReachFactor(cos) : 1);
            _zonePoints[i] = corner + camera.EgoToScreen(center + along * (cos * r) + across * (sin * r), true);
        }
        DrawOutline(list, _zonePoints, color);

        // how far it reaches, at the lowest point of the outline
        var lowest = -1;
        for (var i = 0; i < ZoneSegments; i++)
            if (!float.IsNaN(_zonePoints[i].X) && (lowest < 0 || _zonePoints[i].Y > _zonePoints[lowest].Y)) lowest = i;
        if (lowest < 0 || !label) return;
        var (text, at) = ($"{radius * (nozzle ? ReachFactor(Math.Cos(2 * Math.PI * lowest / ZoneSegments)) : 1):F0} m", _zonePoints[lowest] + new float2(6, -20));
        list.AddText(at + new float2(1, 1), new byte4(0, 0, 0, 200), text);   // a shadow, to stay readable on bright ground
        list.AddText(at, new byte4((byte)Math.Min(255, color.X + 60), (byte)Math.Min(255, color.Y + 60), (byte)Math.Min(255, color.Z + 60), 255), text);   // brighter than the line, or it is lost over forest
    }

    private readonly HashSet<Part> _drawnEngines = new(ReferenceEqualityComparer.Instance);

    // The small zone of every engine, in its real shape (positions relative to the camera). An engine can have several nozzles, such as
    // the turbine exhaust beside the main one, and gets one zone. The distance is written once, or the labels cover each other.
    private void DrawEachEngine(ImDrawListPtr list, Camera camera, float2 corner, List<ToxicNozzle> nozzles)
    {
        _drawnEngines.Clear();
        foreach (var n in nozzles)
        {
            if (n.Engine != null && !_drawnEngines.Add(n.Engine)) continue;
            DrawZoneEgo(list, camera, corner, n.Position, n.Exhaust, InstantRadius, NozzleFiring, true, _drawnEngines.Count == 1);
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
                var r = radius * ReachFactor(double3.Dot(way, n.Exhaust));
                far = Math.Max(far, double3.Dot(n.Position - center, way) + r);
                reach = Math.Max(reach, r);
            }
            _zonePoints[i] = corner + camera.EgoToScreen(center + way * far, true);
            if (i < ZoneSegments && !float.IsNaN(_zonePoints[i].X) && (lowest < 0 || _zonePoints[i].Y > _zonePoints[lowest].Y)) { lowest = i; lowestReach = reach; }
        }
        DrawOutline(list, _zonePoints, color);
        if (lowest >= 0)   // how far it reaches from an engine
        {
            var (text, at) = ($"{lowestReach:F0} m", _zonePoints[lowest] + new float2(6, -20));
            list.AddText(at + new float2(1, 1), new byte4(0, 0, 0, 200), text);   // a shadow, to stay readable on bright ground
            list.AddText(at, new byte4((byte)Math.Min(255, color.X + 60), (byte)Math.Min(255, color.Y + 60), (byte)Math.Min(255, color.Z + 60), 255), text);
        }
        return center;
    }

    private static double3 Perpendicular(double3 v)
    {
        var p = double3.Cross(v, Math.Abs(v.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0));
        return p / p.Length();
    }
}
