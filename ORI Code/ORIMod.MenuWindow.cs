using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// PentARA's settings window, made of the same pieces as the game's own settings (ConsoleStyle and ConsoleWidgets): the pages on the left, the
// options of one page in the middle, and on the right a drawing and a few words about the option under the mouse. Above them a search bar and
// the three levels. The options themselves are listed in ORIMod.MenuOptions.cs, the drawings are in ORIMod.MenuPictures.cs.
public partial class Mod
{
    private sealed class Option
    {
        public string Label = "", Help = "", Also = "";          // Also: other words to find it with
        public string? Name;                                     // the setting it changes, if it is one
        public Func<bool>? Under;                                // belongs to the switch above it: one step to the right, and grey while that is off
        public Func<bool>? Off;                                  // cannot be changed just now
        public Action Draw = () => { };
        public bool Wide;                                        // draws itself over the whole width, without a label
        public Func<object, string> Say = v => v.ToString() ?? "";
        public Action<ImDrawListPtr, float2, float2>? Picture;   // where, and how large
        public Action<List<(string What, string Is)>>? Facts;    // lines below the explanation
    }

    private sealed record Group(string Title, Option[] Options);
    private sealed record Page(string Title, Group[] Groups, Action<List<(string What, string Is)>>? Now);

    private Page[]? _pages;
    private string[] _pageNames = [];
    private int _page;
    private bool _menuCentre;
    private float _menuScroll = -1;
    private Option? _shown;                                      // what the right-hand side explains
    private (string Title, string Help) _shownWords;             // or a button that is no option
    private long _resetAsked = long.MinValue / 2;

    // one pixel at the normal size of the game's letters
    private static float Unit => ConsoleStyle.FrameHeightPx / 26f;

    private void MakeMenu()
    {
        _pages = MakePages();
        _pageNames = Array.ConvertAll(_pages, p => p.Title.ToUpperInvariant());
    }

    private void DrawMenu()
    {
        if (_pages == null) MakeMenu();
        var s = Unit;
        var screen = ImGui.GetMainViewport();
        var most = screen.WorkSize - new float2(32, 32);
        ImGui.SetNextWindowSizeConstraints(new float2(Math.Min(620 * s, most.X), Math.Min(340 * s, most.Y)), most);
        ImGui.SetNextWindowPos(screen.GetCenter(), _menuCentre ? ImGuiCond.Always : ImGuiCond.FirstUseEver, new float2(0.5f, 0.5f));
        var size = _menuCentre ? ImGuiCond.Always : ImGuiCond.FirstUseEver;
        _menuCentre = false;      // asked for by the test bridge
        if (!_guideOpen && !_setupShown) KeepInFront();
        if (!ConsoleStyle.BeginWindow("PentARA menu", "PENTARA", "PNT-B5", $"{ModName} v{Version}", ref _menuOpen, new float2(1180 * s, 760 * s),
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse, size)) return;
        try
        {
            ConsoleStyle.PushWidgetStyle();
            try { DrawMenuBody(s); }
            finally { ConsoleStyle.PopWidgetStyle(); }
        }
        finally { ConsoleStyle.EndWindow(); }
    }

    // Loading a save puts the instruments in front of everything
    private Vehicle? _frontFor;
    private int _front;

    private void KeepInFront()
    {
        if (!ReferenceEquals(_frontFor, Program.ControlledVehicle)) (_frontFor, _front) = (Program.ControlledVehicle, 40);
        if (_front <= 0) return;
        _front--;
        ImGui.SetNextWindowFocus();
    }

    private void DrawMenuBody(float s)
    {
        CheckLevels();
        var layout = ConsoleStyle.CurrentLayout;
        var pad = ConsoleStyle.ContentPaddingPx;
        var at = layout.BodyPos + new float2(pad, pad);
        var room = layout.BodySize - new float2(pad * 2, pad * 2);
        var row = ConsoleStyle.FrameHeightPx;

        // the search bar and the levels
        var levels = Math.Min(330 * s, room.X * 0.45f);
        ConsoleStyle.BeginBody("PentARASearch", at, new float2(room.X - levels - pad, row), ImGuiWindowFlags.NoScrollbar);
        DrawSearchBar();
        ConsoleStyle.EndBody();
        ConsoleStyle.BeginBody("PentARALevels", at + new float2(room.X - levels, 0), new float2(levels, row), ImGuiWindowFlags.NoScrollbar);
        DrawLevels();
        ConsoleStyle.EndBody();
        at += new float2(0, row + pad);
        room -= new float2(0, row + pad);

        // the pages
        var rail = ConsoleWidgets.NavRailWidth(_pageNames) + ConsoleStyle.WindowBorderThicknessPx;
        var searching = _menuWords.Length > 0;
        ConsoleStyle.BeginBody("PentARARail", at, new float2(rail, room.Y), ImGuiWindowFlags.NoScrollbar);
        var active = searching ? -1 : _page;
        if (ConsoleWidgets.NavRail("PentARANav", _pageNames, ref active, default, room.Y, out var used)) OpenPage(active);
        DrawFuel(at + new float2(ConsoleWidgets.NavRailTextInsetPx, used + 8 * s), new float2(rail - ConsoleWidgets.NavRailTextInsetPx - 10 * s, room.Y - used - 8 * s), s);
        ConsoleStyle.EndBody();

        // the options, and what the one under the mouse does. A narrow window has no room for that: there it is a note beside the mouse
        var explain = room.X > 900 * s ? 330 * s : 0;
        var middle = room.X - rail - pad - (explain > 0 ? explain + pad * 2 : 0);
        ConsoleStyle.BeginBody("PentARAOptions", at + new float2(rail + pad, 0), new float2(middle, room.Y));
        if (_menuScroll >= 0) { ImGui.SetScrollY(_menuScroll); _menuScroll = -1; }
        if (searching) DrawFound(explain <= 0);
        else DrawPage(_pages![_page], explain <= 0);
        ConsoleStyle.EndBody();
        if (explain > 0)
        {
            var side = at + new float2(room.X - explain, 0);
            ImGui.GetWindowDrawList().AddLine(side - new float2(pad, 0), side + new float2(-pad, room.Y), ConsoleStyle.HairlineU32, ConsoleStyle.WindowBorderThicknessPx);
            ConsoleStyle.BeginBody("PentARAExplain", side, new float2(explain, room.Y));
            Explain(s);
            ConsoleStyle.EndBody();
        }
        DrawMenuFoot();
    }

    private void OpenPage(int page)
    {
        if (page < 0 || page >= _pages!.Length) return;
        if (_menuSearch != "") SearchMenu("");
        _page = page;
        _shown = null;
        _shownWords = default;
        _menuScroll = 0;
        _menuCheck = 0;
    }

    // For the test bridge: a page by its name, and an option on it as if the mouse is there
    private void ShowPage(string page, string? option)
    {
        if (_pages == null) MakeMenu();
        OpenPage(Array.FindIndex(_pages!, p => p.Title.StartsWith(page, StringComparison.OrdinalIgnoreCase)));
        if (option == null) return;
        foreach (var group in _pages![_page].Groups) foreach (var one in group.Options) if (one.Label.StartsWith(option, StringComparison.OrdinalIgnoreCase)) _shown = one;
    }

    // ---------------------------------------------------------------- the options

    private void DrawPage(Page page, bool notes)
    {
        for (var i = 0; i < page.Groups.Length; i++)
        {
            if (i > 0) ImGui.Dummy(new float2(0, 5 * Unit));
            ConsoleWidgets.RegionHeader(page.Groups[i].Title);
            foreach (var option in page.Groups[i].Options)
            {
                if (_shown == null && _shownWords.Title == null) _shown = option;      // something to read when a page opens
                DrawOption(option, notes);
            }
        }
    }

    private void DrawFound(bool notes)
    {
        if (_menuFound.Count == 0) { PlainText("Nothing found. Try another word.", ConsoleStyle.TextMuted); return; }
        for (var i = 0; i < _menuFound.Count; i++)
        {
            if (i > 0) ImGui.Dummy(new float2(0, 5 * Unit));
            ConsoleWidgets.RegionHeader(_menuFound[i].Page.Title);
            foreach (var option in _menuFound[i].Options) DrawOption(option, notes);
        }
    }

    private void DrawOption(Option option, bool notes)
    {
        var s = Unit;
        var row = ConsoleStyle.FrameHeightPx;
        var usable = (option.Under?.Invoke() ?? true) && option.Off?.Invoke() != true;
        var step = option.Under != null ? 22 * s : 0;
        var list = ImGui.GetWindowDrawList();
        if (step > 0)
        {
            // hangs from the switch above it
            var from = ImGui.GetCursorScreenPos() + new float2(11 * s, 0);
            list.AddLine(from - new float2(0, 5 * s), from + new float2(0, row * 0.5f), ConsoleStyle.HairlineU32, ConsoleStyle.WindowBorderThicknessPx);
            list.AddLine(from + new float2(0, row * 0.5f), from + new float2(9 * s, row * 0.5f), ConsoleStyle.HairlineU32, ConsoleStyle.WindowBorderThicknessPx);
            ImGui.Indent(step);
        }
        ConsoleStyle.PushDisabled(!usable);
        try
        {
            if (option.Wide) option.Draw();
            else
            {
                var min = ImGui.GetCursorScreenPos();
                var width = ConsoleStyle.ContentAvailWidth();
                if (ReferenceEquals(option, _shown)) list.AddRectFilled(min, min + new float2(width, row), ConsoleStyle.ApplyAlpha(ConsoleStyle.RowHoverWashU32));
                ConsoleStyle.PushLabelFont();
                _labelWidth = ImGui.CalcTextSize(option.Label).X + 16 * s;
                ConsoleStyle.PopFont();
                ConsoleWidgets.BeginRow(option.Label);
                var over = ConsoleWidgets.RowHovered && ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);      // not under an open list
                option.Draw();
                EndEvenRow();
                _labelWidth = 0;
                if (over) (_shown, _shownWords) = (option, default);
                if (over && notes && option.Help != "") ConsoleWidgets.WrappedTooltip(option.Help);
                // a white mark in front of what is not as the level has it
                if (option.Name != null && _menuChanged.Contains(option.Name))
                    list.AddRectFilled(min + new float2(0, 4 * s), min + new float2(2 * s, row - 4 * s), ConsoleStyle.ApplyAlpha(ConsoleStyle.TextPrimaryU32));
                if (_menuWords.Length > 0)
                {
                    ConsoleStyle.PushLabelFont();
                    MarkFound(option.Label, min + new float2(ConsoleWidgets.RowLabelInsetPx, (row - ImGui.GetFontSize()) * 0.5f));
                    ConsoleStyle.PopFont();
                    ShowWhy(option);
                }
            }
        }
        finally
        {
            ConsoleStyle.PopDisabled();
            if (step > 0) ImGui.Unindent(step);
        }
    }

    // The same distance after every kind of row
    private static void EndEvenRow()
    {
        var from = ConsoleWidgets.RowMin;
        ConsoleWidgets.EndRow();
        ImGui.SetCursorScreenPos(from);
        ImGui.Dummy(new float2(0, ConsoleStyle.FrameHeightPx + 4 * Unit - ImGui.GetStyle().ItemSpacing.Y));
    }

    private static void DrawSwitch(string name, ref bool value, bool inverted)
    {
        var shown = value != inverted;
        if (!ConsoleWidgets.Checkbox(name, ref shown, false)) return;
        value = shown != inverted;
        SettingChanged(name);
    }

    private static void DrawNumber(string name, ref double value, float from, float to, double step, Func<double, string> say)
    {
        var shown = (float)value;
        string first = say(from), last = say(to), widest = "10% a day";      // so that all sliders are equally long
        if (!ConsoleWidgets.SliderFloat(name, ref shown, from, to, say(value), first.Length > widest.Length ? first : last.Length > widest.Length ? last : widest, false)) return;
        var stepped = Math.Clamp(Math.Round(Math.Round(shown / step) * step, 3), from, to);
        if (stepped == value) return;
        value = stepped;
        SettingChanged(name);
    }

    private static float _labelWidth;       // of the row that is drawn now: a row of choices leaves this much free on its left

    // A row of choices, wider than the other controls. Returns the one that was clicked, or -1
    private static int DrawChoice(string id, string[] names, int picked, float wide)
    {
        var right = ConsoleWidgets.RowMin.X + ConsoleStyle.ContentAvailWidth() + (ImGui.GetCursorScreenPos().X - ConsoleWidgets.RowMin.X);
        ImGui.SetCursorScreenPos(new float2(Math.Max(right - wide * Unit, ConsoleWidgets.RowMin.X + Math.Max(_labelWidth, 90 * Unit)), ConsoleWidgets.RowMin.Y));
        return ConsoleWidgets.Segmented(id, names, picked);
    }

    // which of the choices the mouse is on, or -1
    private static int ChoiceUnderMouse(int count)
    {
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) return -1;
        var from = ImGui.GetItemRectMin();
        var wide = ImGui.GetItemRectMax().X - from.X;
        return wide <= 0 ? -1 : Math.Clamp((int)((ImGui.GetMousePos().X - from.X) / wide * count), 0, count - 1);
    }

    // For a button that is no option of its own: what it does, on the right
    private void ExplainItem(string title, string help)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) (_shown, _shownWords) = (null, (title, help));
    }

    // ---------------------------------------------------------------- the levels: relaxed, normal, realistic

    private static readonly string[] LevelNames = Array.ConvertAll(Presets, p => p.Name.ToUpperInvariant());
    private readonly HashSet<string> _menuChanged = [];                       // settings that are not as the nearest level has them
    private readonly List<(string What, string Is)> _menuNow = [];            // the lines below "Right now"
    private int _menuLevel = 1;
    private long _menuCheck;

    // What a level makes of a setting: its own value, or how PentARA comes
    private static object? LevelValue(Preset level, string name) =>
        IsSetting(name) && level.Changes.TryGetValue(name, out var own) && Array.IndexOf(HazardSettings, name) >= 0 ? own : _defaults.GetValueOrDefault(name);

    // A few times a second is enough
    private void CheckLevels()
    {
        var time = Environment.TickCount64;
        if (time < _menuCheck) return;
        _menuCheck = time + 200;
        var fewest = int.MaxValue;
        foreach (var i in LevelOrder)
        {
            var other = 0;
            foreach (var name in HazardSettings)
                if (name != nameof(DryRun) && SettingField(name) is { } field && !Equals(field.GetValue(null), LevelValue(Presets[i], name))) other++;
            if (other < fewest) (fewest, _menuLevel) = (other, i);
        }
        _menuChanged.Clear();
        foreach (var page in _pages!)
            foreach (var group in page.Groups)
                foreach (var option in group.Options)
                    if (option.Name is { } name && SettingField(name) is { } field && !Equals(field.GetValue(null), LevelValue(Presets[_menuLevel], name))) _menuChanged.Add(name);
        _menuNow.Clear();
        try { if (Universe.CurrentSystem != null) _pages[_page].Now?.Invoke(_menuNow); }
        catch (Exception e) { _menuNow.Clear(); Log($"menu, right now: {e.Message}"); }      // a craft can vanish at any time
    }

    private static readonly int[] LevelOrder = [1, 0, 2];      // when two are just as near, normal wins

    private void DrawLevels()
    {
        var clicked = ConsoleWidgets.Segmented("PentARALevel", LevelNames, _menuLevel);
        if (clicked >= 0) { ApplyPreset(Presets[clicked]); _menuCheck = 0; }
        var at = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        if (!ImGui.IsWindowHovered() || !ImGui.IsMouseHoveringRect(at, at + size)) return;
        var over = Presets[Math.Clamp((int)((ImGui.GetMousePos().X - at.X) / size.X * Presets.Length), 0, Presets.Length - 1)];
        (_shown, _shownWords) = (null, (over.Name, over.Help));
    }

    // ---------------------------------------------------------------- the right-hand side

    private void Explain(float s)
    {
        if (_shown is not { } option)
        {
            if (_shownWords.Title == null) return;
            ConsoleWidgets.RegionHeader(_shownWords.Title);
            Words(_shownWords.Help);
            DrawNow(s);
            DrawTracks(s);
            return;
        }
        ConsoleWidgets.RegionHeader(option.Label);
        var width = ConsoleStyle.ContentAvailWidth();
        if (option.Picture != null)
        {
            var at = ImGui.GetCursorScreenPos();
            var size = new float2(width, 196 * s);
            ImGui.Dummy(size);
            ConsoleWidgets.InputWell(at, size);
            var list = ImGui.GetWindowDrawList();
            list.PushClipRect(at + new float2(1, 1), at + size - new float2(1, 1), true);
            ConsoleStyle.PushSignatureFont();
            try { option.Picture(list, at, size); }
            finally { ConsoleStyle.PopFont(); list.PopClipRect(); }
            ImGui.Dummy(new float2(0, 2 * s));
        }
        Words(option.Help);
        if (option.Name is { } name && SettingField(name)?.GetValue(null) is { } value)
        {
            ImGui.Dummy(new float2(0, 3 * s));
            ConsoleWidgets.Readout("Now", option.Say(value));
            var normal = LevelValue(Presets[_menuLevel], name);
            if (Array.Exists(Presets, p => !Equals(LevelValue(p, name), _defaults.GetValueOrDefault(name))))
                foreach (var level in Presets) ConsoleWidgets.Readout(level.Name, LevelValue(level, name) is { } its ? option.Say(its) : "");
            else if (normal != null) ConsoleWidgets.Readout("As it comes", option.Say(normal));
            if (_menuChanged.Contains(name) && normal != null)
            {
                ImGui.Dummy(new float2(0, 1 * s));
                if (ConsoleWidgets.Button($"BACK TO {option.Say(normal).ToUpperInvariant()}", "back", new float2(width, ConsoleStyle.FrameHeightPx))) PutBack(name);
            }
        }
        if (option.Facts != null)
        {
            _facts.Clear();
            option.Facts(_facts);
            ImGui.Dummy(new float2(0, 3 * s));
            foreach (var (what, its) in _facts) ConsoleWidgets.Readout(what, its);
        }
        DrawNow(s);
        DrawTracks(s);
    }

    private readonly List<(string What, string Is)> _facts = [];

    private void DrawNow(float s)
    {
        if (_menuNow.Count == 0 || _menuWords.Length > 0) return;
        ImGui.Dummy(new float2(0, 6 * s));
        ConsoleWidgets.RegionHeader("Right now");
        foreach (var (what, its) in _menuNow) ConsoleWidgets.Readout(what, its);
    }

    private void PutBack(string name)
    {
        if (LevelValue(Presets[_menuLevel], name) is not { } value || SettingField(name) is not { } field) return;
        field.SetValue(null, value);
        SettingChanged(name);
        _menuCheck = 0;
    }

    private static void Words(string text)
    {
        ConsoleStyle.PushValueFont();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ConsoleStyle.ContentAvailWidth());
        PlainText(text, ConsoleStyle.TextLabel);
        ImGui.PopTextWrapPos();
        ConsoleStyle.PopFont();
    }

    // ---------------------------------------------------------------- the bottom

    private void DrawMenuFoot()
    {
        var page = _pages![_page];
        var changed = _menuChanged.Count;
        var here = false;
        foreach (var group in page.Groups) foreach (var option in group.Options) here |= option.Name != null && _menuChanged.Contains(option.Name);
        var asked = Environment.TickCount64 - _resetAsked < 4000;
        var reset = asked ? "CLICK AGAIN" : "RESET PAGE";
        ConsoleStyle.BeginFooter();
        ConsoleStyle.FooterStatus($"{LevelNames[_menuLevel]}{(changed > 0 ? $", {changed} CHANGED" : "")}. SAVED AUTOMATICALLY", false);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        ConsoleStyle.FooterRightAlign(ConsoleWidgets.ButtonWidth(reset) + ConsoleWidgets.ButtonWidth("GUIDE") + ConsoleWidgets.ButtonWidth("CLOSE") + gap * 2 + (DevBuild ? ConsoleWidgets.ButtonWidth("FIRST START") + gap : 0));
        ConsoleStyle.PushDisabled(!here || _menuWords.Length > 0);
        if (ConsoleWidgets.Button(reset))
        {
            if (asked) foreach (var group in page.Groups) foreach (var option in group.Options) if (option.Name != null) PutBack(option.Name);
            _resetAsked = asked ? long.MinValue / 2 : Environment.TickCount64;
        }
        ConsoleStyle.PopDisabled();
        ExplainItem("Reset page", $"Puts the options of the page {page.Title} back to how the level {Presets[_menuLevel].Name} has them.");
        ImGui.SameLine();
        if (DevBuild)       // to look at it again (Onyx): it only comes by itself the first time
        {
            if (ConsoleWidgets.Button("FIRST START")) SetupDone = false;
            ExplainItem("First-start window", "Only in dev versions: shows the window from the first start again.");
            ImGui.SameLine();
        }
        if (ConsoleWidgets.Button("GUIDE")) _guideOpen = true;
        ExplainItem("Guide", "The window with the basics of pentaborane.");
        ImGui.SameLine();
        if (ConsoleWidgets.Button("CLOSE")) _menuOpen = false;
        ConsoleStyle.EndFooter();
    }

    // ---------------------------------------------------------------- search

#if DEV
    private const bool DevBuild = true;
#else
    private const bool DevBuild = false;
#endif
    private string _menuSearch = "";
    private string[] _menuWords = [];
    private readonly List<(Page Page, List<Option> Options)> _menuFound = [];

    private void DrawSearchBar()
    {
        var wide = ConsoleStyle.ContentAvailWidth();
        var clear = _menuSearch != "" ? ConsoleWidgets.ButtonWidth("X") + ImGui.GetStyle().ItemSpacing.X : 0;
        ImGui.SetNextItemWidth(wide - clear);
        var input = new ImInputString(64, _menuSearch);
        var typed = ImGui.InputText("##search", input);
        if (typed) SearchMenu(input.ToString());
        LetKeysGo(typed);
        if (_menuSearch == "" && !ImGui.IsItemActive())
            ImGui.GetWindowDrawList().AddText(ImGui.GetItemRectMin() + ImGui.GetStyle().FramePadding, ConsoleStyle.TextMutedU32, "Search all options...");
        if (clear <= 0) return;
        ImGui.SameLine();
        if (ConsoleWidgets.Button("X", "clear", new float2(ConsoleWidgets.ButtonWidth("X"), ConsoleStyle.FrameHeightPx))) SearchMenu("");
    }

    // A text box takes every key until it is left. Back at the craft, the keys must fly it again:
    // the box lets go at a click outside this window, or when the pointer is outside and nobody has typed for three seconds
    private static long _typedAt;

    private static void LetKeysGo(bool typed)
    {
        if (!ImGui.IsItemActive()) return;
        var now = Environment.TickCount64;
        if (typed || ImGui.IsItemActivated()) _typedAt = now;
        if (ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)) return;
        if (now - _typedAt > 3000 || ImGui.IsAnyMouseDown()) ImGui.Internal.ClearActiveID();
    }

    private void SearchMenu(string text)
    {
        if (_pages == null) MakeMenu();
        _menuSearch = text;
        _menuWords = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _menuScroll = 0;      // the best place to start reading
        _shown = null;
        _shownWords = default;
        _menuFound.Clear();
        if (_menuWords.Length == 0) return;
        FindOptions(true);
        if (_menuFound.Count == 0) FindOptions(false);
        if (_menuFound.Count > 0) _shown = _menuFound[0].Options[0];
    }

    // whole: in an explanation only a whole word counts, or "wind" also finds every "window"
    private void FindOptions(bool whole)
    {
        foreach (var page in _pages!)
        {
            var found = new List<Option>();
            foreach (var group in page.Groups)
            {
                Option? parent = null;
                foreach (var option in group.Options)
                {
                    if (option.Under == null) parent = option;
                    if (!Array.TrueForAll(_menuWords, w => WordAt(option.Label, w) >= 0 || WordAt(page.Title, w) >= 0 || WordAt(group.Title, w) >= 0 || WordAt(option.Also, w) >= 0 || WordAt(option.Help, w, whole) >= 0)) continue;
                    if (option.Under != null && parent != null && !found.Contains(parent)) found.Add(parent);     // the switch it belongs to
                    found.Add(option);
                }
            }
            if (found.Count > 0) _menuFound.Add((page, found));
        }
    }

    // Where a word starts with this, or -1. Only at the start of a word: "fire" should not find "misfire". whole: up to its end, but for an s
    private static int WordAt(string text, string word, bool whole = false)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (!whole || EndsAt(text, at + word.Length))) return at;
        return -1;
    }

    private static bool EndsAt(string text, int at) => at >= text.Length || !char.IsLetterOrDigit(text[at]) || (text[at] == 's' && EndsAt(text, at + 1));

    // Marks what was searched for in a text that was just drawn: the same letters in white, on amber
    private void MarkFound(string text, float2 from)
    {
        var list = ImGui.GetWindowDrawList();
        foreach (var word in _menuWords)
        {
            var at = WordAt(text, word);
            if (at < 0) continue;
            var left = at == 0 ? 0 : ImGui.CalcTextSize(text[..at]).X;
            var found = text.Substring(at, word.Length);
            var wide = ImGui.CalcTextSize(found).X;
            list.AddRectFilled(from + new float2(left - 1, 0), from + new float2(left + wide + 1, ImGui.GetFontSize() + 1), Ink(ConsoleStyle.Pending * 0.55f));
            list.AddText(from + new float2(left, 0), Ink(ConsoleStyle.TextPrimary), found);
        }
    }

    // When the word is only in the explanation, the sentence it is in is shown below the option
    private void ShowWhy(Option option)
    {
        foreach (var word in _menuWords)
        {
            if (WordAt(option.Label, word) >= 0 || WordAt(option.Help, word) is var at && at < 0) continue;
            var start = option.Help.LastIndexOfAny(SentenceEnds, at) + 1;
            var end = option.Help.IndexOfAny(SentenceEnds, at);
            // a point inside a number is no end
            while (end >= 0 && end + 1 < option.Help.Length && option.Help[end] != '\n' && option.Help[end + 1] != ' ' && option.Help[end + 1] != '\n') end = option.Help.IndexOfAny(SentenceEnds, end + 1);
            var line = option.Help[start..(end < 0 ? option.Help.Length : end)].Trim();
            var inset = ConsoleWidgets.RowLabelInsetPx + 12 * Unit;
            var room = Math.Max(20, (int)((ConsoleStyle.ContentAvailWidth() - inset) / ImGui.CalcTextSize("m").X) - 6);
            if (line.Length > room)
            {
                var first = Math.Clamp(WordAt(line, word) - room / 3, 0, line.Length - room);
                if (first > 0) first = line.IndexOf(' ', first) + 1;      // not from halfway a word
                line = (first > 0 ? "..." : "") + line.Substring(first, Math.Min(room, line.Length - first)).Trim() + (first + room < line.Length ? "..." : "");
            }
            ImGui.Indent(inset);
            var from = ImGui.GetCursorScreenPos();
            PlainText(line, ConsoleStyle.TextMuted);
            MarkFound(line, from);
            ImGui.Unindent(inset);
            return;
        }
    }

    private static readonly char[] SentenceEnds = ['.', '\n'];
}
