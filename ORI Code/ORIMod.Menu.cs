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
            Toggle("Exposure panel", nameof(ShowExposurePanel), ref ShowExposurePanel, "Lists exposed kittens while there are any.");
            Toggle("Exposure warnings", nameof(ExposureWarnings), ref ExposureWarnings, "On-screen warnings as a kitten's exposure gets worse.");
            Toggle("Special death messages", nameof(SpecialDeathMessages), ref SpecialDeathMessages, "Sometimes replaces the poisoning message with a less serious one.");

            ImGui.SeparatorText("Hazards");
            Toggle("Kittens can die from exposure", nameof(DryRun), ref DryRun, "Off: kittens still get exposed, but nobody dies of it.", inverted: true);
            Toggle("Leaks catch fire in air", nameof(IgnitionEnabled), ref IgnitionEnabled, "Pentaborane ignites by itself on contact with air.");
            Toggle("Ruptured tanks empty", nameof(DrainTanks), ref DrainTanks, "A failed pentaborane tank loses its fuel.");
            Toggle("Match explosions to the fuel", nameof(FuelAwareExplosions), ref FuelAwareExplosions,
                   "Green only where pentaborane was released, and sized by how much. Off: anything on a pentaborane vehicle explodes green.");
            Slider("Exposure radius (m)", nameof(Radius), ref Radius, 10, 500);

            if (DevVersion)
            {
                ImGui.SeparatorText("Experimental");
                Toggle("Exhaust follows the plume", nameof(DirectionalExhaust), ref DirectionalExhaust,
                       "The danger zone reaches further down the exhaust and less to the sides.");
                Toggle("Lasting contamination", nameof(ContaminationEnabled), ref ContaminationEnabled,
                       "Pentaborane explosions near the ground leave it poisonous, worst at ground zero.");
                if (ContaminationEnabled) Slider("Contamination lasts (hours)", nameof(ContaminationHours), ref ContaminationHours, 1, 240);
                Toggle("Suits protect", nameof(SuitProtectionEnabled), ref SuitProtectionEnabled, "EVA suits keep part of the poison out.");
                if (SuitProtectionEnabled) Slider("Suit protection", nameof(SuitProtection), ref SuitProtection, 0, 0.95f, "%.2f");
                Toggle("Lifetime exposure", nameof(LifetimeExposureEnabled), ref LifetimeExposureEnabled, "Every dose makes a kitten more vulnerable to the next.");
            }

            ImGui.Separator();
            if (ImGui.Button("Reset to defaults")) ResetSettings();
            PlainText($"PentARA v{Version}");
        }
        ImGui.End();   // always, also when the window is folded up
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
    }

    private static void Slider(string label, string name, ref double value, float from, float to, string format = "%.0f")
    {
        var shown = (float)value;
        ImGui.SetNextItemWidth(150);
        if (!ImGui.SliderFloat(label, ref shown, from, to, format, ImGuiSliderFlags.AlwaysClamp)) return;
        value = shown;
        SettingChanged(name);
    }

    // ---------------------------------------------------------------- exposure panel

    private static readonly float4 WarningColor = new(1f, 0.85f, 0.25f, 1f);
    private static readonly float4 CriticalColor = new(1f, 0.35f, 0.25f, 1f);
    private static readonly float4 SafeColor = new(0.65f, 0.95f, 0.55f, 1f);

    private void DrawExposurePanel()
    {
        var screen = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(screen.Pos + new float2(screen.Size.X - 290, screen.Size.Y * 0.4f), ImGuiCond.FirstUseEver);   // clear of the instruments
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
    private static readonly byte4 NozzleFiring = new(255, 70, 50, 230);
    private static readonly byte4 NozzleIdle = new(150, 230, 90, 130);
    private static readonly byte4 CloudZone = new(190, 255, 60, 220);
    private static readonly byte4 SiteZone = new(255, 170, 40, 220);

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
            // one outline for a cluster of engines: the zones overlap almost completely
            var nozzle = _drawNozzles[0];
            DrawZone(list, camera, corner, nozzle.Position, nozzle.Exhaust, Radius, firing ? NozzleFiring : NozzleIdle, true);
            if (firing) DrawZone(list, camera, corner, nozzle.Position, nozzle.Exhaust, InstantRadius, NozzleFiring, true);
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
    private void DrawZone(ImDrawListPtr list, Camera camera, float2 corner, double3 center, double3 exhaust, double radius, byte4 color, bool nozzle)
    {
        var toCamera = -camera.EclToEgo(center);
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
            _zonePoints[i] = corner + camera.EclToScreen(center + along * (cos * r) + across * (sin * r), true);
        }
        ImGuiHelper.DrawPolyline(list, _zonePoints, color, 2f, false);
    }

    private static double3 Perpendicular(double3 v)
    {
        var p = double3.Cross(v, Math.Abs(v.Z) < 0.9 ? new double3(0, 0, 1) : new double3(1, 0, 0));
        return p / p.Length();
    }
}
