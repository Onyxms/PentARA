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

    private static byte4 Bytes(float4 c, float bright = 1) => new((byte)(c.X * bright * 255), (byte)(c.Y * bright * 255), (byte)(c.Z * bright * 255), 255);
}
