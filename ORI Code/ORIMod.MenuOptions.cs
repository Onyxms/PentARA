using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// Every option of PentARA's menu, once, with its explanation: the pages and the search bar both read this list (ORIMod.MenuWindow.cs).
// An option this build does not have (see IsSetting) is left out, and so are a group and a page without any.
public partial class Mod
{
    private delegate ref T Field<T>();

    private static Option? Tick(string label, string name, Field<bool> value, string help, Func<bool>? under = null, string also = "", bool inverted = false,
                                Action<ImDrawListPtr, float2, float2>? picture = null) =>
        !IsSetting(name) ? null : new Option
        {
            Label = label, Help = help, Name = name, Under = under, Also = also, Picture = picture,
            Say = v => (bool)v != inverted ? "on" : "off", Draw = () => DrawSwitch(name, ref value(), inverted),
        };

    private static Option? Number(string label, string name, Field<double> value, float from, float to, double step, Func<double, string> say, string help,
                                  Func<bool>? under = null, string also = "", Action<ImDrawListPtr, float2, float2>? picture = null) =>
        !IsSetting(name) ? null : new Option
        {
            Label = label, Help = help, Name = name, Under = under, Also = also, Picture = picture,
            Say = v => say((double)v), Draw = () => DrawNumber(name, ref value(), from, to, step, say),
        };

    private static Option Press(string label, string button, string help, Action click, Func<bool>? under = null, string also = "") => new()
    {
        Label = label, Help = help, Under = under, Also = also,
        Draw = () => { if (ConsoleWidgets.Button(button, label, new float2(ConsoleWidgets.RowControlWidth, ConsoleStyle.FrameHeightPx))) click(); },
    };

    // asks for a second click, like the page reset at the bottom
    private long _resetAllAsked = long.MinValue / 2;

    private void ResetAllButton()
    {
        var asked = Environment.TickCount64 - _resetAllAsked < 4000;
        if (!ConsoleWidgets.Button(asked ? "CLICK AGAIN" : "RESET ALL", "reset all", new float2(ConsoleWidgets.RowControlWidth, ConsoleStyle.FrameHeightPx))) return;
        if (asked) ResetSettings();
        _resetAllAsked = asked ? long.MinValue / 2 : Environment.TickCount64;
    }

    private Page[] MakePages()
    {
        var pages = new List<Page>();
        void Add(string title, Action<List<(string What, string Is)>>? now, params (string Title, Option?[] Options)[] groups)
        {
            var there = groups.Select(g => new Group(g.Title, g.Options.OfType<Option>().ToArray())).Where(g => g.Options.Length > 0).ToArray();
            if (there.Length > 0) pages.Add(new Page(title, there, now));
        }

        Add("Poison", NowPoison,
            ("Kittens",
            [
                Tick("Kittens can die from exposure", nameof(DryRun), () => ref DryRun, "Off: kittens still get exposed, but nobody dies of it.", also: "death deadly kill", inverted: true),
                Tick("Lifetime exposure", nameof(LifetimeExposureEnabled), () => ref LifetimeExposureEnabled, "Every dose makes a kitten more vulnerable to the next.", also: "health records"),
                Tick("Suits protect", nameof(SuitProtectionEnabled), () => ref SuitProtectionEnabled, "EVA suits keep part of the poison out.", also: "space suit"),
                Number("Suit protection", nameof(SuitProtection), () => ref SuitProtection, 0, 0.95f, 0.05, v => $"{v * 100:F0}%", "The share of the poison a suit keeps out.", () => SuitProtectionEnabled),
            ]),
            ("Danger zone",
            [
                Number("Exposure radius", nameof(Radius), () => ref Radius, 10, 500, 5, v => $"{v:F0} m",
                       "How far from a firing engine the poison reaches. The further away, the longer it takes to work.", also: "danger zone distance", picture: PictureZone),
                Tick("Exhaust follows the plume", nameof(DirectionalExhaust), () => ref DirectionalExhaust,
                     "The danger zone reaches further down the exhaust and less to the sides, instead of the same distance all round. Close to the ground the flame spreads out, and is as dangerous on every side.",
                     also: "shape", picture: PictureZone),
            ]),
            ("Poisoned ground",
            [
                Tick("Lasting contamination", nameof(ContaminationEnabled), () => ref ContaminationEnabled, "Pentaborane explosions near the ground leave it poisonous, worst at ground zero.", also: "site", picture: PictureGround),
                Number("How long", nameof(ContaminationHours), () => ref ContaminationHours, 1, 240, 1, v => $"{v:F0} h", "In game time. The ground gets cleaner bit by bit until then.", () => ContaminationEnabled, "contamination hours", PictureGround),
            ]));

        Add("Explosions", NowExplosions,
            ("Kittens",
            [
                Tick("Fireballs kill at once", nameof(DeadlyFireballs), () => ref DeadlyFireballs, "A kitten inside the fire of a pentaborane explosion dies at once. Off: only the poison cloud can kill it."),
            ]),
            ("Rockets",
            [
                Tick("Explosions damage parts", nameof(BlastEnabled), () => ref BlastEnabled,
                     "A big explosion breaks the parts around it, a small one only what is close, or nothing. For every fuel, not only pentaborane.", also: "blast", picture: PictureBlast),
                Number("Blast strength", nameof(BlastStrength), () => ref BlastStrength, 0.1f, 3, 0.1, v => $"{v:F1} x", "How much a big explosion breaks. 1 is as strong as calculated for the real thing.", () => BlastEnabled, "explosions", PictureBlast),
            ]),
            ("Look",
            [
                Tick("Match explosions to the fuel", nameof(FuelAwareExplosions), () => ref FuelAwareExplosions,
                     "Green only where pentaborane was released, and sized by how much. Off: anything on a pentaborane vehicle explodes green.", also: "colour color"),
            ]));

        Add("Leaks + fuel", NowLeaks,
            ("Leaks",
            [
                Tick("Leaks catch fire in air", nameof(IgnitionEnabled), () => ref IgnitionEnabled, "Pentaborane ignites by itself on contact with air.", also: "burn"),
                Tick("Ruptured tanks empty", nameof(DrainTanks), () => ref DrainTanks, "A failed pentaborane tank loses its fuel.", also: "broken burst"),
            ]),
            ("", []));



        Add("Messages", null,
            ("On the screen",
            [
                new Option { Label = "What PentARA tells you", Help = "All: warnings and death messages. Warnings: says nothing when a kitten dies of poisoning. Deaths: only that. None: kittens can still be poisoned and die, but nothing says so.",
                             Draw = DrawMessageChoice, Also = "messages all none" },
                Tick("Exposure warnings", nameof(ExposureWarnings), () => ref ExposureWarnings, "A kitten has breathed in pentaborane and should move away.", also: "messages", picture: Sample("Hunter: pentaborane exposure, move away")),
                Tick("Smell jokes", nameof(SmellJokes), () => ref SmellJokes, "A kitten notices a strange smell just before the first warning. Not always in time.", also: "messages"),
                Tick("Critical warnings", nameof(CriticalWarnings), () => ref CriticalWarnings, "A kitten is close to dying.", also: "messages", picture: Sample("Hunter: CRITICAL pentaborane exposure")),
                Tick("Death messages", nameof(DeathMessages), () => ref DeathMessages, "A kitten died of pentaborane poisoning. Off: they still die, but nothing on screen says so. Other deaths are always shown."),
                Tick("Special death messages", nameof(SpecialDeathMessages), () => ref SpecialDeathMessages, "Sometimes replaces the poisoning message with a less serious one.", () => DeathMessages, "jokes"),
            ]),
            ("Sounds",
            [
                new Option { Label = "Volume", Help = "How loud PentARA's sounds are. All the way to the left turns them off. You hear the chime when you let go. The interface volume in the game's settings counts as well.",
                             Name = nameof(SoundVolume), Say = v => SayVolume((double)v), Draw = DrawVolume, Also = "sound mute loud" },
                Tick("Exposure chime", nameof(ExposureSound), () => ref ExposureSound, "A chime when a kitten has breathed in pentaborane.", also: "sound"),
                Tick("Critical alarm", nameof(CriticalSound), () => ref CriticalSound, "Keeps beeping while a kitten is close to dying.", also: "sound"),
            ]));

        Add("Display", NowDisplay,
            ("In flight",
            [
                Tick("Show the danger zones", nameof(ShowExposureRadius), () => ref ShowExposureRadius, IsSetting(nameof(ContaminationEnabled)) ? "Draws the danger zone of every pentaborane engine, poison cloud and contaminated site." : "Draws the danger zone of every pentaborane engine and poison cloud.", also: "exposure radius circle", picture: PictureColours),
                new Option { Label = "Danger zone colours", Help = "Other colours for the danger zones, for players who are colour-blind.", Name = nameof(ZoneColors), Say = v => ZonePalettes[(int)Math.Clamp((double)v, 0, ZonePalettes.Length - 1)].Name,
                             Draw = DrawZoneColours, Also = "colors palette", Picture = PictureColours },
                Tick("Exposure panel", nameof(ShowExposurePanel), () => ref ShowExposurePanel, "A small window that lists exposed kittens while there are any."),
            ]),
            ("In the vehicle editor",
            [
                Tick("Show the danger zones", nameof(ShowEditorZones), () => ref ShowEditorZones, "Shows how far kittens have to stay from the pentaborane engines of the craft you are building.", also: "editor zones"),
            ]),
            ("Performance",
            [
                Tick("Clear old debris", nameof(ClearOldDebris), () => ref ClearOldDebris,
                     "Removes wreckage after a while, for when a lot of it slows the game down. This goes for all debris, not only from pentaborane rockets, and for fairings and panels you drop. Stages with a fuel tank that you separate yourself stay. Never removes kittens, crewed or controllable craft, or anything with an engine."),
                Number("Debris stays", nameof(DebrisMinutes), () => ref DebrisMinutes, 1, 60, 1, v => $"{v:F0} min", "Minutes in game time, so it passes faster in time warp.", () => ClearOldDebris),
            ]),
            ("PentARA",
            [
                Press("First-start window", "SHOW", "The basics and the few choices from the first start.", () => { SetupDone = false; SettingChanged(nameof(SetupDone)); }, also: "setup set up again welcome"),
                new Option { Label = "Everything back to normal", Help = "Puts every option on every page back to how PentARA comes. Click twice.", Also = "defaults reset all", Draw = ResetAllButton },
                Tick("Test bridge", nameof(BridgeEnabled), () => ref BridgeEnabled, "Lets a tool on this PC drive the game through files, to test the mod. Restart the game after changing it.", also: "testing"),
            ]));

        return pages.ToArray();
    }

    // ---------------------------------------------------------------- options with a control of their own


    private static readonly string[] MessageChoices = ["ALL", "WARNINGS", "DEATHS", "NONE"];

    private static void DrawMessageChoice()
    {
        var warns = ExposureWarnings && CriticalWarnings;
        var picked = ExposureWarnings != CriticalWarnings ? -1 : warns ? DeathMessages ? 0 : 1 : DeathMessages ? 2 : 3;
        var clicked = DrawChoice("messages", MessageChoices, picked, 360);
        if (clicked >= 0) SetMessages(clicked <= 1, clicked is 0 or 2);
    }

    private static string SayVolume(double v) => v < 0.5 ? "off" : $"{v:F0}%";

    private static void DrawVolume()
    {
        DrawNumber(nameof(SoundVolume), ref SoundVolume, 0, 100, 1, SayVolume);
        if (ImGui.IsItemDeactivated() && SoundVolume > 0) Play("PentARA_Warning");      // to hear how loud it is now
    }

    private static void DrawZoneColours()
    {
        if (!ConsoleWidgets.BeginComboControl("zone colours", Palette.Name, false)) return;
        foreach (var (title, sets) in ZoneGroups)
        {
            if (title != "") PlainText(title, ConsoleStyle.TextMuted);
            foreach (var i in sets)
            {
                var set = ZonePalettes[i];
                if (ImGui.Selectable(set.Medical == "" ? set.Name : $"{set.Name} ({set.Medical})", i == ZonePaletteIndex)) { ZoneColors = i; SettingChanged(nameof(ZoneColors)); }
                ConsoleWidgets.ItemTooltip(set.Help);
            }
        }
        ConsoleWidgets.EndComboControl();
    }


    // ---------------------------------------------------------------- "Right now", for the page that is open

    private readonly List<ToxicNozzle> _nowNozzles = [];

    private void NowPoison(List<(string What, string Is)> now)
    {
        var ship = Program.ControlledVehicle;
        _nowNozzles.Clear();
        if (ship is { IsDisposed: false }) PentaboraneNozzles(ship, true, _nowNozzles);
        now.Add(("Your boron engines", _nowNozzles.Count > 0 ? "firing" : "off"));
        var near = double.MaxValue;
        foreach (var k in _kittens) if (!k.IsDisposed && ship is { IsDisposed: false } && !ReferenceEquals(k, ship)) near = Math.Min(near, (k.GetPositionEcl() - ship.GetPositionEcl()).Length());
        now.Add(("Kittens outside", _kittens.Count == 0 ? "none" : near < 5000 ? $"{_kittens.Count}, at {near:F0} m" : _kittens.Count.ToString()));
        now.Add(("Poison clouds", _clouds.Count == 0 ? "none" : _clouds.Count.ToString()));
    }

    private void NowExplosions(List<(string What, string Is)> now)
    {
        now.Add(("Craft on fire", _burning.Count == 0 ? "none" : _burning.Count.ToString()));
        now.Add(("Fireballs", _fireballs.Count == 0 ? "none" : _fireballs.Count.ToString()));
        now.Add(("Poison clouds", _clouds.Count == 0 ? "none" : _clouds.Count.ToString()));
    }

    private void NowLeaks(List<(string What, string Is)> now)
    {
        now.Add(("Craft on fire", _burning.Count == 0 ? "none" : _burning.Count.ToString()));
    }


    private void NowDisplay(List<(string What, string Is)> now)
    {
        now.Add(("Exposed kittens", _exposure.Count == 0 ? "none" : _exposure.Count.ToString()));
        now.Add(("Pieces of debris", _debris.Count == 0 ? "none" : _debris.Count.ToString()));
    }
}
