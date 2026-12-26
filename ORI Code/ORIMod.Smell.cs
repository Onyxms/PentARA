using KSA;

namespace PentARA;

// Smell jokes: a kitten notices a smell just before the first exposure warning. One kitten at a time, or a crowd in one cloud would fill
// the screen. The smells are the real ones:
//   pentaborane  pungent, like sour milk (NIOSH Pocket Guide)
//   exhaust      burnt: hot, acrid smoke, the fuel itself is gone
//   the ground   what is left of a spill: stale and sour
public partial class Mod
{
    private static bool SmellJokes = true;
    private const double SmellDose = 0.05;      // of a lethal dose; the first warning comes at WarningDose
    private const long SmellGapMs = 20000;
    private readonly HashSet<string> _smelled = new();   // until they are well again
    private long _lastSmell = -SmellGapMs;
    private readonly Queue<string> _toldSmells = new();   // the last few lines, so that they do not come back straight away

    // [a|b|c] becomes one of its choices, see ORIMod.MixedDeaths.cs
    private static readonly string[] FuelSmells =
    {
        "{0} smells [sour milk|milk that has gone off|very old milk]. [There is no milk on this mission.|The milk is fine. The tank is not.|Nobody packed milk.]",
        "{0} asks who left the milk out. [It was the rocket.|Nobody did.|Everybody looks at the tank.]",
        "{0} checks the date on the milk. [It is not the milk.|The milk is fine.|There is no milk.]",
        "{0} smells something sharp and sour. [Time to walk away.|It is getting stronger.|It is coming from the tank.]",
        "{0} wrinkles their nose. [Sour milk?|Something has curdled.|That is a very sour smell.]",
        "{0} has a sour smell in their helmet. [It was not there before.|It was not breakfast.|It is not their breath.]",
        "{0} thinks the [yoghurt|cream|cheese] has turned. [There is no fridge out here.|It has not.|That is rocket fuel.]",
        "{0}'s nose starts to sting. [Sour, too.|That is not dust.|Best not to sniff again.]",
        "{0} sniffs. Sour. {0} sniffs again. [Do not sniff again.|Still sour.|That was one sniff too many.]",
        "{0} loves milk. [Not this milk.|This is not milk.|This smells like last month's.]",
        "{0} can smell the fuel. [If you can smell it, you are too close.|Fuel should stay in the tank.|That is already too much.]",
        "{0} sneezes. The air is [sour|sharp and sour|stinging]. [Please move upwind.|Upwind is that way.|Walk, do not sniff.]",
    };
    private static readonly string[] ExhaustSmells =
    {
        "{0} smells burning. [It is supposed to burn. Over there.|The rocket is on. Step back.|That is the engine.]",
        "{0} smells hot, bitter smoke. [It is green.|It comes from the engine.|Barbecue is cancelled.]",
        "{0} gets a throat full of [scratchy|bitter|dusty] smoke. [Further away is better.|That was the exhaust.|Hold that cough and walk.]",
        "{0} smells a struck match. [A very big one.|A green one.|It has not gone out yet.]",
        "{0} tastes something [metallic|chalky|bitter] in the air. [Do not lick the exhaust.|That used to be fuel.|It is not seasoning.]",
        "{0}'s whiskers smell singed. [Too close.|The engine is that way. Go the other way.|They might be.]",
        "{0}'s eyes are watering. [It is not a sad launch.|It is the smoke.|No onions were harmed.]",
        "{0} smells fireworks. [Those are not fireworks.|Please watch from further away.|Same colour, worse idea.]",
    };
    private static readonly string[] GroundSmells =
    {
        "{0} smells old, sour milk on the ground. [Do not cry over it. Leave.|Something was spilled here.|Watch your step.]",
        "{0} sniffs the ground. [It smells stale and sour.|Something happened here.|The ground should not smell like that.]",
        "{0} has stepped in something sour. [Do not lick that paw.|Those boots need a wash.|Step back out of it.]",
        "{0} smells a spill that nobody mopped up. [It is still there.|It is still working.|Do not volunteer.]",
        "{0} wonders why nothing smells fresh here. [Something blew up here.|The dirt has gone off.|Try over there.]",
    };

    private string SmellLine(string id)
    {
        var lines = _causes.TryGetValue(id, out var cause) && cause == DeathCause.Exhaust ? ExhaustSmells
            : cause == DeathCause.Ground ? GroundSmells : FuelSmells;
        var fresh = lines.Where(l => !_toldSmells.Contains(l)).ToArray();
        var line = fresh.Length > 0 ? fresh[Random.Shared.Next(fresh.Length)] : lines[Random.Shared.Next(lines.Length)];
        _toldSmells.Enqueue(line);
        if (_toldSmells.Count > 4) _toldSmells.Dequeue();
        return string.Format(Mix(line), id);
    }

    private void NoteSmell(string id, double dose)
    {
        if (dose <= 0) { _smelled.Remove(id); return; }
        if (dose < SmellDose || !_smelled.Add(id)) return;
        var now = Environment.TickCount64;
        if (!SmellJokes || dose >= WarningDose || now - _lastSmell < SmellGapMs) return;   // past the warning it is too late for a hint
        _lastSmell = now;
        try
        {
            var text = SmellLine(id);
            TimedAlert.CreateWarning(text, 6);
            Log($"smell: {text}");
        }
        catch (Exception e) { Log($"smell message error: {e.Message}"); }
    }
}
