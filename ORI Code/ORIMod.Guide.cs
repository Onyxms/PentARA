using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// The basics of pentaborane: on the left of the first-start window (ORIMod.Setup.cs), and in a window of its own that opens from the menu, or
// when a world is first open after the game starts and the player has not seen it yet.
public partial class Mod
{
    private static bool GuideSeen = false;
    private bool _guideOpen, _guideShown, _guideDone;   // done: closed, so not again until the game restarts

    private void GuideUpdate()
    {
        if (SetupUpdate()) return;
        if (!GuideSeen && !_guideDone && !_guideOpen && Universe.CurrentSystem != null && !Program.EditorFlag) _guideOpen = true;
        if (_guideOpen) DrawGuide();
    }

    private void DrawGuide()
    {
        var s = Unit;
        var screen = ImGui.GetMainViewport();
        var most = screen.WorkSize - new float2(32, 32);
        ImGui.SetNextWindowPos(screen.GetCenter(), ImGuiCond.Appearing, new float2(0.5f, 0.5f));
        if (!_guideShown) ImGui.SetNextWindowFocus();   // in front of the menu and the instruments
        KeepInFront();
        _guideShown = true;
        bool open = true, done = false;
        if (ConsoleStyle.BeginWindow("PentARA guide", "THE BASICS", "PNT-B5", $"{ModName} v{Version}", ref open, new float2(Math.Min(560 * s, most.X), Math.Min(620 * s, most.Y)),
                ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse, ImGuiCond.Always))
        {
            try
            {
                ConsoleStyle.PushWidgetStyle();
                try
                {
                    var layout = ConsoleStyle.CurrentLayout;
                    var pad = ConsoleStyle.ContentPaddingPx;
                    ConsoleStyle.BeginBody("PentARAGuide", layout.BodyPos + new float2(pad, pad), layout.BodySize - new float2(pad * 2, pad * 2));
                    Basics(s, true);
                    ConsoleStyle.EndBody();
                    ConsoleStyle.BeginFooter();
                    ConsoleStyle.FooterStatus("ALSO UNDER MODS > PENTARA", false);
                    var ok = 94 * s;
                    ConsoleStyle.FooterRightAlign(ConsoleWidgets.ButtonWidth("ALL OPTIONS") + ok + ImGui.GetStyle().ItemSpacing.X);
                    if (ConsoleWidgets.Button("ALL OPTIONS")) _menuOpen = done = true;
                    ImGui.SameLine();
                    done |= ConsoleWidgets.PrimaryButton("GOT IT", new float2(ok, ConsoleStyle.FrameHeightPx));
                    ConsoleStyle.EndFooter();
                }
                finally { ConsoleStyle.PopWidgetStyle(); }
            }
            finally { ConsoleStyle.EndWindow(); }
        }
        if (open && !done) return;
        _guideOpen = _guideShown = false;
        _guideDone = true;
        if (!GuideSeen) { GuideSeen = true; SettingChanged(nameof(GuideSeen)); }
    }

    private static void Basics(float s, bool alone)
    {
        if (!alone) ConsoleWidgets.RegionHeader("The basics");
        Words("Pentaborane is a strong, green-burning fuel, and very poisonous. Kittens inside a capsule are safe. Kittens outside are not.");
        ImGui.Dummy(new float2(0, 2 * s));
        GuidePicture(s);
        ImGui.Dummy(new float2(0, 2 * s));
        Point(NozzleFiring, $"A firing engine kills within {InstantRadius * ReachFactor(1):F0} m, poisons within {Radius * ReachFactor(1):F0} m.");
        Point(CloudZone, $"A broken or exploded tank leaves a poison cloud for {Math.Min(CloudSeconds, LeakSeconds):F0} to {Math.Max(CloudSeconds, LeakSeconds):F0} seconds.");
        if (IgnitionEnabled) Point(SiteZone, $"In air it also catches fire, and the rocket explodes {CookOffSeconds:F0} seconds later.");
        Point(Bright(ConsoleStyle.Positive), "Moved away in time? The poison wears off by itself.");
        if (!alone) return;
        ConsoleWidgets.BeginRow("Show the danger zones in flight");
        DrawSwitch(nameof(ShowExposureRadius), ref ShowExposureRadius, false);
        ConsoleWidgets.EndRow();
    }

    private static byte4 Bright(float4 c) => new((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255), 255);

    // A line of text with a small square in its colour
    private static void Point(byte4 color, string text)
    {
        var s = Unit;
        var from = ImGui.GetCursorScreenPos();
        var side = 10 * s;
        var top = from + new float2(0, (ImGui.GetFontSize() - side) * 0.5f + 1);
        ImGui.GetWindowDrawList().AddRectFilled(top, top + new float2(side, side), Ink(color));
        ImGui.Indent(20 * s);
        Words(text);
        ImGui.Unindent(20 * s);
    }

    // A rocket engine with its two zones and three kittens. Not to scale: the real zones are too different in size.
    private static void GuidePicture(float s)
    {
        var list = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var size = new float2(ConsoleStyle.ContentAvailWidth(), 224 * s);
        ImGui.Dummy(size);
        ConsoleWidgets.InputWell(at, size);
        list.PushClipRect(at + new float2(1, 1), at + size - new float2(1, 1), true);
        ConsoleStyle.PushSignatureFont();
        var engine = at + new float2(size.X * 0.37f, size.Y * 0.46f);
        var big = size.X * 0.31f;
        var small = 50 * s;
        list.AddCircleFilled(engine, big, Ink(NozzleFiring, 0.13f), 64);
        list.AddCircle(engine, big, Ink(NozzleFiring), 64, 1.5f * s);
        list.AddCircleFilled(engine, small, Ink(NozzleFiring, 0.3f), 48);
        list.AddCircle(engine, small, Ink(NozzleFiring), 48, 1.5f * s);
        Rocket(list, engine, s);
        // every kitten stands in the middle of its own zone, so that none of them touches a line or the rocket
        void Stand(float x, float y, float r, Mood mood, string text, float4 color)
        {
            var spot = engine + new float2(x, y);
            Kitten(list, spot, r, mood);
            Write(list, spot + new float2(0, r + 5 * s), text, color, 0.5f);
        }
        float head = 14 * s, wide = KittenWide * head;
        var tiny = 10.5f * s;                                                                       // between the rocket and the line of the small zone
        Stand(-31 * s, 5 * s, tiny, Mood.Dead, "", ConsoleStyle.Danger);
        Write(list, engine + new float2(0, small + 5 * s), $"{InstantRadius * ReachFactor(1):F0} m: dies at once", ConsoleStyle.Danger, 0.5f);
        Stand((small + big) * 0.5f, 10 * s, Math.Min(head, (big - small) * 0.5f / KittenWide - 4 * s), Mood.Sick, "poisoned", ConsoleStyle.Pending);
        var safe = $"past {Radius * ReachFactor(1):F0} m: safe";
        var right = at.X + size.X - engine.X;
        Stand(Math.Max(big + wide + 4 * s, Math.Min(big * 1.5f, right - ImGui.CalcTextSize(safe).X * 0.5f - 8 * s)), 10 * s, head, Mood.Well, safe, ConsoleStyle.Positive);
        ConsoleStyle.PopFont();
        list.PopClipRect();
    }

    private static byte4 WithAlpha(byte4 c, byte a) => new(c.X, c.Y, c.Z, a);
}
