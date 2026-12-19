using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// The colours of the danger zones, with sets for players who are colour-blind.
//
// The sets are calculated, not chosen by eye: each is compared the way somebody with that kind of colour blindness sees it (Machado,
// 2009). In the standard set the closest two colours are then only 13 to 23 apart (CIE Lab); in each set made for them 50 or more.
// For the weak kinds (half-way to blind) red can stay a firing engine and yellow a cloud. The two kinds without colour vision go by the
// thickness and brightness of the line; those were chosen by reasoning, as there is no such calculation for them.
public partial class Mod
{
    private static double ZoneColors = 0;   // which set, a number from 0 (as it comes)

    private sealed record ZonePalette(string Name, string Medical, string Help, byte4 Firing, byte4 Idle, byte4 Cloud, byte4 Site, bool ByThickness = false);

    // The setting is saved as the place in this list, so add new ones at the end. ZoneGroups decides what the player sees where.
    private static readonly ZonePalette[] ZonePalettes =
    {
        new("Standard", "", "Red, green, yellow-green and orange.",
            new(255, 70, 50, 230), new(150, 230, 90, 130), new(190, 255, 60, 220), new(255, 170, 40, 220)),
        new("Red-blind", "protanopia", "No red-sensitive cones: red looks very dark, and blurs together with green and brown.",
            new(255, 255, 60, 245), new(0, 120, 255, 220), new(0, 255, 255, 230), new(255, 120, 0, 240)),
        new("Green-blind", "deuteranopia", "No green-sensitive cones: red, green and brown are very hard to tell apart.",
            new(255, 255, 0, 245), new(0, 255, 255, 190), new(120, 120, 255, 235), new(255, 0, 60, 240)),
        new("Blue-blind", "tritanopia", "No blue-sensitive cones: blue looks like green, and yellow looks pale, pinkish or grey.",
            new(255, 60, 60, 240), new(0, 230, 230, 190), new(255, 255, 255, 230), new(255, 150, 200, 230)),
        new("No colour vision", "achromatopsia", "Only shades of grey. Told apart by how thick and bright the line is, with a dark edge. The thickest is a firing engine.",
            new(255, 255, 255, 255), new(150, 150, 150, 255), new(225, 225, 225, 255), new(185, 185, 185, 255), true),
        new("Green-weak", "deuteranomaly", "Green-sensitive cones are shifted, so green looks more yellow or red. The most common kind.",
            new(255, 60, 40, 245), new(0, 180, 180, 220), new(255, 255, 0, 230), new(0, 120, 255, 240)),
        new("Red-weak", "protanomaly", "Red-sensitive cones are shifted, so red and orange look duller, darker or browner.",
            new(255, 60, 0, 245), new(0, 180, 180, 220), new(255, 255, 0, 230), new(180, 60, 220, 240)),
        new("Blue-weak", "tritanomaly", "Blue-sensitive cones are weaker, so blue looks greener, and yellow, orange and red can mix up.",
            new(255, 60, 40, 245), new(60, 180, 255, 210), new(255, 255, 0, 230), new(180, 0, 255, 240)),
        new("Blue cones only", "blue-cone monochromacy", "Only the blue-sensitive cones work. White, blue and yellow, also told apart by how thick the line is, with a dark edge. The thickest is a firing engine.",
            new(255, 255, 255, 255), new(150, 150, 150, 255), new(90, 160, 255, 255), new(255, 220, 0, 255), true),
    };

    private static readonly (string Title, int[] Sets)[] ZoneGroups =
    {
        ("", new[] { 0 }),
        ("Red-green", new[] { 5, 6, 2, 1 }),
        ("Blue-yellow", new[] { 7, 3 }),
        ("Complete", new[] { 4, 8 }),
    };

    private static int ZonePaletteIndex => double.IsFinite(ZoneColors) ? (int)Math.Clamp(ZoneColors, 0, ZonePalettes.Length - 1) : 0;
    private static ZonePalette Palette => ZonePalettes[ZonePaletteIndex];
    private static byte4 NozzleFiring => Palette.Firing;
    private static byte4 NozzleIdle => Palette.Idle;
    private static byte4 CloudZone => Palette.Cloud;
    private static byte4 SiteZone => Palette.Site;

    private static void DrawOutline(ImDrawListPtr list, float2[] points, byte4 color)
    {
        var width = 2f;
        if (Palette.ByThickness)
        {
            width = color == NozzleFiring ? 6f : color == CloudZone ? 4f : color == SiteZone ? 3f : 1.5f;
            ImGuiHelper.DrawPolyline(list, points, new byte4(0, 0, 0, 230), width + 3, false);
        }
        ImGuiHelper.DrawPolyline(list, points, color, width, false);
    }

    private static void ZoneColorChoice()
    {
        ImGui.SetNextItemWidth(190);
        if (ImGui.BeginCombo("Danger zone colours", Palette.Name, ImGuiComboFlags.HeightLargest))
        {
            foreach (var (title, sets) in ZoneGroups)
            {
                if (title != "") ImGui.SeparatorText(title);
                foreach (var i in sets)
                {
                    var set = ZonePalettes[i];
                    if (ImGui.Selectable(set.Medical == "" ? set.Name : $"{set.Name} ({set.Medical})", i == ZonePaletteIndex)) { ZoneColors = i; SettingChanged(nameof(ZoneColors)); }
                    ImGui.SetItemTooltip(set.Help);
                }
            }
            ImGui.EndCombo();
        }
        HelpMark("Other colours for the danger zones, for players who are colour-blind.");

        // what each colour means, in that colour
        PlainText("Engine firing", Solid(NozzleFiring));
        ImGui.SameLine();
        PlainText("Engine off", Solid(NozzleIdle));
        ImGui.SameLine();
        PlainText("Poison cloud", Solid(CloudZone));
        if (!ContaminationEnabled) return;
        ImGui.SameLine();
        PlainText("Ground", Solid(SiteZone));
    }

    private static float4 Solid(byte4 c) => new(c.X / 255f, c.Y / 255f, c.Z / 255f, 1);
}
