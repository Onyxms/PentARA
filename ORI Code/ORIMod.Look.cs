using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// The colours of PentARA's windows since 1.0: the game's own (ConsoleStyle), which KSA uses for its settings, the Esc menu, the vehicle editor and its pop-ups.
// Dark grey panels with thin grey lines, light grey for what is picked, and only three real colours: amber, red and green. They are read from the game, so if KSA ever changes them, PentARA follows.
// Only the colours: the boxes stay square.
public partial class Mod
{
    private static readonly (ImGuiCol Of, Func<float4> Color)[] LookColors =
    [
        (ImGuiCol.WindowBg, () => ConsoleStyle.Panel), (ImGuiCol.ChildBg, () => ConsoleStyle.Panel), (ImGuiCol.PopupBg, () => ConsoleStyle.PanelRaised),
        (ImGuiCol.TitleBg, () => ConsoleStyle.PanelRaised), (ImGuiCol.TitleBgActive, () => ConsoleStyle.PanelRaised), (ImGuiCol.TitleBgCollapsed, () => ConsoleStyle.PanelRaised),
        (ImGuiCol.Border, () => ConsoleStyle.Frame), (ImGuiCol.Separator, () => ConsoleStyle.Hairline), (ImGuiCol.SeparatorHovered, () => ConsoleStyle.TextMuted), (ImGuiCol.SeparatorActive, () => ConsoleStyle.TextLabel),
        (ImGuiCol.Text, () => ConsoleStyle.TextPrimary), (ImGuiCol.TextDisabled, () => ConsoleStyle.TextMuted), (ImGuiCol.TextSelectedBg, () => ConsoleStyle.Frame),
        (ImGuiCol.FrameBg, () => ConsoleStyle.Inset), (ImGuiCol.FrameBgHovered, () => ConsoleStyle.Frame), (ImGuiCol.FrameBgActive, () => ConsoleStyle.Frame),
        (ImGuiCol.CheckMark, () => ConsoleStyle.TextPrimary), (ImGuiCol.SliderGrab, () => SliderHandle), (ImGuiCol.SliderGrabActive, () => ConsoleStyle.TextMuted),
        (ImGuiCol.Button, () => ConsoleStyle.PanelRaised), (ImGuiCol.ButtonHovered, () => ConsoleStyle.Frame), (ImGuiCol.ButtonActive, () => ConsoleStyle.TextMuted),
        (ImGuiCol.Header, () => ConsoleStyle.Frame), (ImGuiCol.HeaderHovered, () => ConsoleStyle.TextMuted), (ImGuiCol.HeaderActive, () => ConsoleStyle.TextLabel),
        (ImGuiCol.PlotHistogram, () => ConsoleStyle.TextLabel), (ImGuiCol.PlotHistogramHovered, () => ConsoleStyle.TextPrimary),
        (ImGuiCol.ScrollbarBg, () => ConsoleStyle.Inset), (ImGuiCol.ScrollbarGrab, () => ConsoleStyle.Frame), (ImGuiCol.ScrollbarGrabHovered, () => ConsoleStyle.TextMuted), (ImGuiCol.ScrollbarGrabActive, () => ConsoleStyle.TextLabel),
        (ImGuiCol.ResizeGrip, () => ConsoleStyle.Frame), (ImGuiCol.ResizeGripHovered, () => ConsoleStyle.TextMuted), (ImGuiCol.ResizeGripActive, () => ConsoleStyle.TextLabel), (ImGuiCol.NavCursor, () => ConsoleStyle.ActiveTool),
    ];
    private static float4 SliderHandle => ConsoleStyle.Frame + (ConsoleStyle.TextMuted - ConsoleStyle.Frame) * 0.35f;      // dark enough to read the number that stands on it
    private static int _lookColors, _lookSizes;

    // around everything PentARA draws in one frame
    static partial void LookOn()
    {
        (WarningColor, CriticalColor, SafeColor) = (ConsoleStyle.Pending, ConsoleStyle.Danger, ConsoleStyle.Positive);
        foreach (var (of, color) in LookColors) { ImGui.PushStyleColor(of, color()); _lookColors++; }
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, ConsoleStyle.WindowBorderThicknessPx); _lookSizes++;
    }

    static partial void LookOff()
    {
        if (_lookSizes > 0) ImGui.PopStyleVar(_lookSizes);
        if (_lookColors > 0) ImGui.PopStyleColor(_lookColors);
        (_lookColors, _lookSizes) = (0, 0);
    }

    // ---------------------------------------------------------------- the small windows during a flight

    // Where the player dragged them to, as a part of the screen. 0: still where they come up. The game itself does not remember the place of windows with its frame
    private static double TankWindowX = 0, TankWindowY = 0, ExposureWindowX = 0, ExposureWindowY = 0;
    private static readonly SmallWindow _tankFrame = new("PentARA tanks", "FUEL TANKS", nameof(TankWindowX), nameof(TankWindowY)) { Folded = true };      // only a button until something leaks
    private static readonly SmallWindow _exposureFrame = new("PentARA exposure", "EXPOSURE", nameof(ExposureWindowX), nameof(ExposureWindowY));

    // In the same frame as the menu, which is the game's own: a title bar with a button to fold it up and one to close it, and as big as what is in it
    private sealed class SmallWindow(string id, string title, string placeX, string placeY)
    {
        private ConsoleCollapse _fold;
        private float2 _at = new(float.NaN, float.NaN), _size;
        private int _frame = -9;
        private bool _dragged;

        public bool Folded { set => _fold.IsCollapsed = value; }

        // True: put the lines in it, then End(). False: it is folded up, or not there; no End()
        // As long as the player has not moved it, it covers nothing: it stands below the window beside it
        public bool Begin(ref bool open, float2 corner, bool inFront, SmallWindow? beside = null)
        {
            var screen = ImGui.GetMainViewport();
            var (x, y) = ((float)(double)SettingField(placeX)!.GetValue(null)!, (float)(double)SettingField(placeY)!.GetValue(null)!);
            var moved = x > 0 || y > 0;
            if (moved) corner = screen.Pos + new float2(x * screen.Size.X, y * screen.Size.Y);
            if (!moved && beside != null && ImGui.GetFrameCount() - beside._frame < 2 && beside.Covers(corner, _size)) corner.Y = beside.Next(_size.Y, screen);
            var follow = !moved && !_dragged && !ImGui.IsMouseDown(ImGuiMouseButton.Left);
            ImGui.SetNextWindowPos(corner, inFront || follow ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
            if (inFront) ImGui.SetNextWindowFocus();
            if (!ConsoleStyle.BeginWindow(id, title, "PNT-B5", ref open, ref _fold, new float2(Least, ConsoleStyle.TitlebarHeight * 2),
                    ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)) return false;
            Remember(screen);
            ImGui.Dummy(new float2(Least - ConsoleStyle.ContentPaddingPx * 2, 0));      // room for the title and its buttons
            if (_fold.IsCollapsed) { ConsoleStyle.EndWindow(); return false; }
            ConsoleStyle.PushWidgetStyle();
            return true;
        }

        public static void End()
        {
            ConsoleStyle.PopWidgetStyle();
            ConsoleStyle.EndWindow();
        }

        // Below this window: above it are the game's own gauges. Above it only when there is no room left below
        private float Next(float tall, ImGuiViewportPtr screen)
        {
            var below = _at.Y + _size.Y + ConsoleStyle.ContentPaddingPx;
            return below + tall <= screen.Pos.Y + screen.Size.Y ? below : Math.Max(_at.Y - tall - ConsoleStyle.ContentPaddingPx, screen.WorkPos.Y);
        }

        private bool Covers(float2 at, float2 size) => at.X < _at.X + _size.X && at.X + size.X > _at.X && at.Y < _at.Y + _size.Y && at.Y + size.Y > _at.Y;

        private float Least
        {
            get
            {
                ConsoleStyle.PushSignatureFont();
                var wide = ImGui.CalcTextSize("PNT-B5").X;
                ImGui.PopFont();
                ConsoleStyle.PushLabelFont();
                wide += ImGui.CalcTextSize(title).X;
                ImGui.PopFont();
                return wide + 2 * (ConsoleStyle.CloseButtonSizePx + ConsoleStyle.TitlebarHorizontalPaddingPx) + 4 * ConsoleStyle.TitlebarSignatureGapPx;
            }
        }

        // The place is kept when the player lets go of the window, not when the game moves it back onto the screen
        private void Remember(ImGuiViewportPtr screen)
        {
            var at = ImGui.GetWindowPos();
            if (ImGui.IsMouseDragging(ImGuiMouseButton.Left) && ImGui.IsWindowFocused() && !float.IsNaN(_at.X) && at != _at) _dragged = true;
            (_at, _size, _frame) = (at, ImGui.GetWindowSize(), ImGui.GetFrameCount());
            if (!_dragged || ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
            _dragged = false;
            void Keep(string name, float part) { SettingField(name)!.SetValue(null, Math.Round(Math.Clamp(part, 0.0001, 1), 4)); SettingChanged(name); }
            Keep(placeX, (at.X - screen.Pos.X) / Math.Max(screen.Size.X, 1));
            Keep(placeY, (at.Y - screen.Pos.Y) / Math.Max(screen.Size.Y, 1));
        }
    }

    private static byte4 Bytes(float4 c, float bright = 1) => new((byte)(c.X * bright * 255), (byte)(c.Y * bright * 255), (byte)(c.Z * bright * 255), 255);
}
