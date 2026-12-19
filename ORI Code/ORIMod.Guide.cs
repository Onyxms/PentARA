using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// A short guide, shown when a world is first open after the game starts, until the player ticks "Don't show this again". It can be opened again from the menu.
public partial class Mod
{
    private static bool GuideSeen = false;
    private bool _guideOpen, _guideShown, _guideDone;   // done: closed, so not again until the game restarts

    private void GuideUpdate()
    {
        if (!GuideSeen && !_guideDone && !_guideOpen && Universe.CurrentSystem != null && !Program.EditorFlag) _guideOpen = true;
        if (_guideOpen) DrawGuide();
    }

    private void DrawGuide()
    {
        var screen = ImGui.GetMainViewport();
        var em = ImGui.GetFontSize();
        var size = new float2(em * 34, 0);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        ImGui.SetNextWindowPos(screen.Pos + screen.Size * new float2(0.5f, 0.52f), ImGuiCond.Appearing, new float2(0.5f, 0.5f));
        if (!_guideShown) ImGui.SetNextWindowFocus();   // in front of the instruments
        _guideShown = true;
        var open = true;
        if (ImGui.Begin("Welcome to PentARA", ref open, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoCollapse))
        {
            ImGui.TextWrapped("Pentaborane is a strong, green-burning fuel, and very poisonous. Kittens inside a capsule are safe. Kittens outside are not.");
            GuidePicture(em);
            Point(NozzleFiring, $"A firing engine kills within {InstantRadius:F0} m, and poisons within {Radius:F0} m.");
            Point(CloudZone, $"A broken or exploded tank leaves a poison cloud for {Math.Min(CloudSeconds, LeakSeconds):F0} to {Math.Max(CloudSeconds, LeakSeconds):F0} seconds.");
            if (IgnitionEnabled) Point(SiteZone, $"In air it also catches fire, and the rocket explodes {CookOffSeconds:F0} seconds later.");
            Point(new byte4(165, 242, 140, 255), "Moved away in time? The poison wears off by itself.");
            ImGui.Spacing();
            if (ImGui.Checkbox("Show the danger zones in flight", ref ShowExposureRadius)) SettingChanged(nameof(ShowExposureRadius));
            HelpMark("Draws how far the poison reaches from every engine and cloud.");   // only on the (?), so it does not cover the buttons
            if (ImGui.Checkbox("Don't show this again", ref GuideSeen)) SettingChanged(nameof(GuideSeen));
            ImGui.Separator();
            if (ImGui.Button("Got it")) open = false;
            ImGui.SameLine();
            if (ImGui.Button("Open the PentARA menu")) { _menuOpen = true; open = false; }
            ImGui.SameLine();
            ImGui.TextDisabled("Also under Mods at the top");
        }
        ImGui.End();
        if (open) return;
        _guideOpen = _guideShown = false;
        _guideDone = true;
    }

    private static void Point(byte4 color, string text)
    {
        PlainText("-", Solid(color));
        ImGui.SameLine();
        ImGui.TextWrapped(text);
    }

    // A rocket engine with its two zones and three kittens. Not to scale: the real zones are too different in size.
    private static void GuidePicture(float em)
    {
        var list = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var size = new float2(ImGui.GetContentRegionAvail().X, em * 9);
        ImGui.Dummy(size);
        list.AddRectFilled(at, at + size, new byte4(18, 24, 30, 255), 6, ImDrawFlags.None);
        list.PushClipRect(at, at + size, true);
        var engine = at + new float2(size.X * 0.42f, size.Y * 0.45f);
        float big = em * 9.5f, small = em * 2.6f;
        list.AddCircleFilled(engine, big, WithAlpha(NozzleFiring, 28), 64);
        list.AddCircle(engine, big, NozzleFiring, 64, 2);
        list.AddCircleFilled(engine, small, WithAlpha(NozzleFiring, 80), 48);
        list.AddCircle(engine, small, NozzleFiring, 48, 2);
        // tank, bell, flame
        list.AddTriangleFilled(engine + new float2(-em * 0.55f, em * 0.3f), engine + new float2(em * 0.55f, em * 0.3f), engine + new float2(0, em * 2.7f), new byte4(120, 255, 110, 200));
        list.AddTriangleFilled(engine + new float2(-em * 0.28f, em * 0.3f), engine + new float2(em * 0.28f, em * 0.3f), engine + new float2(0, em * 1.6f), new byte4(240, 255, 235, 255));
        list.AddTriangleFilled(engine + new float2(0, -em * 0.9f), engine + new float2(-em * 0.65f, em * 0.35f), engine + new float2(em * 0.65f, em * 0.35f), new byte4(95, 100, 108, 255));
        list.AddRectFilled(engine + new float2(-em * 0.8f, -em * 4.5f), engine + new float2(em * 0.8f, -em * 0.6f), new byte4(205, 208, 212, 255), 3, ImDrawFlags.None);
        Kitten(list, engine + new float2(-em * 1.6f, em * 0.4f), em, $"{InstantRadius:F0} m: dies at once", new float2(-em * 2.6f, em * 2.6f));
        Kitten(list, engine + new float2(em * 6.2f, em * 1.2f), em, "poisoned", new float2(-em * 1.6f, em * 0.8f));
        Kitten(list, engine + new float2(em * 13f, em * 1.2f), em, $"past {Radius:F0} m: safe", new float2(-em * 2.9f, em * 0.8f));
        list.PopClipRect();
    }

    private static void Kitten(ImDrawListPtr list, float2 at, float em, string text, float2 label)
    {
        var fur = new byte4(245, 245, 245, 255);
        var r = em * 0.42f;
        list.AddTriangleFilled(at + new float2(-r, -r * 0.3f), at + new float2(-r * 0.1f, -r * 0.8f), at + new float2(-r * 0.9f, -r * 1.6f), fur);
        list.AddTriangleFilled(at + new float2(r, -r * 0.3f), at + new float2(r * 0.1f, -r * 0.8f), at + new float2(r * 0.9f, -r * 1.6f), fur);
        list.AddCircleFilled(at, r, fur, 20);
        list.AddCircleFilled(at + new float2(-r * 0.4f, -r * 0.1f), r * 0.16f, new byte4(20, 20, 20, 255), 8);
        list.AddCircleFilled(at + new float2(r * 0.4f, -r * 0.1f), r * 0.16f, new byte4(20, 20, 20, 255), 8);
        list.AddText(at + label, fur, text);
    }

    private static byte4 WithAlpha(byte4 c, byte a) => new(c.X, c.Y, c.Z, a);
}
