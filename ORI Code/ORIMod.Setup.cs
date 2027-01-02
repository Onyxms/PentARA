using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// The first start: one window with the basics of pentaborane on the left (ORIMod.Guide.cs) and the few choices that matter most on the right.
// Every choice works at once and is also in the PentARA menu.
public partial class Mod
{
    private static bool SetupDone = false;

    private bool _setupShown;

    // true while the window is open, so the guide waits for it
    private bool SetupUpdate()
    {
        if (SetupDone || Universe.CurrentSystem == null || Program.EditorFlag) return false;
        if (DrawStart()) return true;
        _setupShown = false;
        SetupDone = true;
        SettingChanged(nameof(SetupDone));
        _guideDone = GuideSeen = true;      // the basics were in this window
        SettingChanged(nameof(GuideSeen));
        return false;
    }

    private bool DrawStart()
    {
        var s = Unit;
        var screen = ImGui.GetMainViewport();
        var most = screen.WorkSize - new float2(32, 32);
        var size = new float2(Math.Min(1260 * s, most.X), Math.Min(660 * s, most.Y));
        ImGui.SetNextWindowPos(screen.GetCenter(), ImGuiCond.Always, new float2(0.5f, 0.5f));
        if (!_setupShown) ImGui.SetNextWindowFocus();   // in front of the instruments
        KeepInFront();
        _setupShown = true;
        bool open = true, done = false;
        if (!ConsoleStyle.BeginWindow("PentARA first start", "WELCOME TO PENTARA", "PNT-B5", $"{ModName} v{Version}", ref open, size,
                ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse, ImGuiCond.Always)) return open;
        try
        {
            ConsoleStyle.PushWidgetStyle();
            try
            {
                var layout = ConsoleStyle.CurrentLayout;
                var pad = ConsoleStyle.ContentPaddingPx;
                var at = layout.BodyPos + new float2(pad, pad);
                var room = layout.BodySize - new float2(pad * 2, pad * 2);
                var left = Math.Min(450 * s, room.X * 0.4f);
                ConsoleStyle.BeginBody("PentARABasics", at, new float2(left, room.Y));
                Basics(s, false);
                ConsoleStyle.EndBody();
                var middle = at + new float2(left + pad, 0);
                ImGui.GetWindowDrawList().AddLine(middle, middle + new float2(0, room.Y), ConsoleStyle.HairlineU32, ConsoleStyle.WindowBorderThicknessPx);
                ConsoleStyle.BeginBody("PentARAChoices", middle + new float2(pad, 0), new float2(room.X - left - pad * 2, room.Y));
                StartChoices(s);
                ConsoleStyle.EndBody();

                ConsoleStyle.BeginFooter();
                ConsoleStyle.FooterStatus("ALL OF THIS IS ALSO UNDER MODS > PENTARA", false);
                var start = 94 * s;
                ConsoleStyle.FooterRightAlign(ConsoleWidgets.ButtonWidth("ALL OPTIONS") + start + ImGui.GetStyle().ItemSpacing.X);
                if (ConsoleWidgets.Button("ALL OPTIONS")) _menuOpen = done = true;
                ImGui.SameLine();
                done |= ConsoleWidgets.PrimaryButton("START", new float2(start, ConsoleStyle.FrameHeightPx));
                ConsoleStyle.EndFooter();
            }
            finally { ConsoleStyle.PopWidgetStyle(); }
        }
        finally { ConsoleStyle.EndWindow(); }
        return open && !done;
    }

    private static void StartChoices(float s)
    {
        ConsoleWidgets.RegionHeader("How dangerous should it be?");
        LevelCards(s);
        ConsoleWidgets.BeginRow("Kittens can die from exposure");
        DrawSwitch(nameof(DryRun), ref DryRun, true);
        EndEvenRow();
        ImGui.Dummy(new float2(0, 2 * s));
        ConsoleWidgets.RegionHeader("Messages");
        ConsoleWidgets.BeginRow("What PentARA tells you");
        DrawMessageChoice();
        EndEvenRow();
        ImGui.Dummy(new float2(0, 2 * s));
        ConsoleWidgets.RegionHeader("Sounds");
        ConsoleWidgets.BeginRow("Volume");
        DrawVolume();
        EndEvenRow();
        ConsoleWidgets.BeginRow("Chime and alarm");
        var on = ExposureSound || CriticalSound;
        if (ConsoleWidgets.Checkbox("sounds", ref on, false))
        {
            ExposureSound = CriticalSound = on;
            SettingChanged(nameof(ExposureSound));
            SettingChanged(nameof(CriticalSound));
        }
        EndEvenRow();
        ImGui.Dummy(new float2(0, 2 * s));
        ConsoleWidgets.RegionHeader("The danger zones");
        ConsoleWidgets.BeginRow("Show them in flight");
        DrawSwitch(nameof(ShowExposureRadius), ref ShowExposureRadius, false);
        EndEvenRow();
        ConsoleWidgets.BeginRow("Colours, also for colour-blind players");
        DrawZoneColours();
        EndEvenRow();
    }

    // ---------------------------------------------------------------- the three levels as cards, with what is different

    private static List<(string What, Func<Preset, string> Is)>? _cardLines;

    private static List<(string What, Func<Preset, string> Is)> CardLines()
    {
        var lines = new List<(string, Func<Preset, string>)>();
        double Of(Preset p, string name) => LevelValue(p, name) is double d ? d : 0;
        string YesNo(Preset p, string name) => LevelValue(p, name) is true ? "yes" : "no";
        void Add(string name, string what, Func<Preset, string> say) { if (IsSetting(name)) lines.Add((what, say)); }
        Add(nameof(Radius), "Danger zone", p => $"{Of(p, nameof(Radius)) * (LevelValue(p, nameof(DirectionalExhaust)) is true ? ExhaustReach : 1):F0} m");
        Add(nameof(NearSeconds), "Deadly close by", p => $"{Of(p, nameof(NearSeconds)):F0} s");
        Add(nameof(FarSeconds), "Deadly at the edge", p => $"{Of(p, nameof(FarSeconds)):F0} s");
        Add(nameof(RecoverRate), "Poison wears off", p => $"{1 / Math.Max(Of(p, nameof(RecoverRate)), 0.001):F0} s");
        Add(nameof(ContaminationHours), "Ground poisonous", p => LevelValue(p, nameof(ContaminationEnabled)) is not true ? "no" : Of(p, nameof(ContaminationHours)) is var h && h > 48 ? $"{h / 24:0.#} days" : $"{h:F0} h");
        return lines;
    }

    private static void LevelCards(float s)
    {
        _cardLines ??= CardLines();
        var gap = 8 * s;
        var at = ImGui.GetCursorScreenPos();
        var width = (ConsoleStyle.ContentAvailWidth() - gap * 2) / 3;
        var line = ImGui.GetFontSize() * 1.35f;
        var tall = 20 * s + line * (_cardLines.Count + 1.2f);
        var list = ImGui.GetWindowDrawList();
        for (var i = 0; i < Presets.Length; i++)
        {
            var from = at + new float2(i * (width + gap), 0);
            var to = from + new float2(width, tall);
            var picked = IsPreset(Presets[i]);
            ImGui.SetCursorScreenPos(from);
            if (ImGui.InvisibleButton("level" + i, new float2(width, tall))) { ApplyPreset(Presets[i]); picked = true; }
            var over = ImGui.IsItemHovered();
            if (over) ConsoleWidgets.WrappedTooltip(Presets[i].Help);
            list.AddRectFilled(from, to, picked ? Ink(ConsoleStyle.PanelRaised) : ConsoleStyle.ApplyAlpha(ConsoleStyle.InsetU32), ConsoleStyle.FrameRoundingPx);
            list.AddRect(from, to, picked ? Ink(ConsoleStyle.ActiveTool) : over ? Ink(ConsoleStyle.TextMuted) : ConsoleStyle.ApplyAlpha(ConsoleStyle.FrameU32), ConsoleStyle.FrameRoundingPx, ImDrawFlags.None, ConsoleStyle.WindowBorderThicknessPx);
            if (picked) list.AddRectFilled(from, new float2(to.X, from.Y + 3 * s), Ink(ConsoleStyle.ActiveTool));
            var inset = 12 * s;
            var y = from.Y + 10 * s;
            list.PushClipRect(from, to, true);
            Write(list, new float2(from.X + inset, y), LevelNames[i], ConsoleStyle.TextPrimary);
            if (picked) Write(list, new float2(to.X - inset, y), "PICKED", ConsoleStyle.TextPrimary, 1);
            y += line * 1.2f;
            foreach (var (what, its) in _cardLines)
            {
                Write(list, new float2(from.X + inset, y), what);
                Write(list, new float2(to.X - inset, y), its(Presets[i]), picked ? ConsoleStyle.TextPrimary : ConsoleStyle.TextLabel, 1);
                y += line;
            }
            list.PopClipRect();
        }
        ImGui.SetCursorScreenPos(at);
        ImGui.Dummy(new float2(width * 3 + gap * 2, tall));
    }

    // Are the hazards set exactly as this preset sets them?
    private static bool IsPreset(Preset preset)
    {
        foreach (var name in HazardSettings)
            if (name != nameof(DryRun) && SettingField(name) is { } field && !Equals(field.GetValue(null), LevelValue(preset, name))) return false;      // dying has its own switch
        return true;
    }
}
