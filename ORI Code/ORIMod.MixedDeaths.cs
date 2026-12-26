using System.Text;

namespace PentARA;

// Death messages with parts that change. Every [a|b|c] becomes one of its choices, so a few lines give hundreds of messages.
// To add one: every choice must make sense with every other choice in the line, and the longest mix should stay under about
// 90 characters. Jokes that only work one way belong in the lists in ORIMod.Exposure.cs.
public partial class Mod
{
    private const double MixedDeathChance = 0.5;   // of the special messages; the rest are whole jokes

    private static readonly string[] AnyMixed =
    {
        "{0} mistook the green gas for [catnip|lime jelly|air freshener|mint tea|a free spa day|a party trick]. [It was not.|Nobody is surprised.|The coroner disagrees.|An easy mistake, once.]",
        "{0} [ignored|chewed|slept on|sat on|knocked over] the [warning sign|safety manual|gas detector|emergency checklist]. [It was right, though.|It was there for a reason.|It had one job.]",
        "{0} has used up [all nine lives|the last spare life|lives one to nine|every life on the list]. [Refunds are not available.|The fuel sends its regards.|Pentaborane says thanks.]",
        "{0} is now [a cautionary tale|a chapter in the safety manual|slightly green|on permanent nap duty|excused from all future launches]. [Blame the fuel.|Blame the boron.|The fuel has no comment.]",
        "{0} was killed by [curiosity|one deep breath|bad timing|a funny smell], with help from [pentaborane|the fuel department|some boron|whoever picked the fuel].",
        "{0}'s last words: \"[It smells like sour milk.|Is it meant to be green?|I can hold my breath.|It's probably fine.|Trust me, I'm a cat.]\" [Classic.|So close.|The gas had the final word.]",
        "{0} [skipped|slept through|walked out of|snored through] the [safety briefing|gas mask lesson|pentaborane lecture|evacuation drill]. [There was cake, too.|It was the short one.|It would have helped.]",
        "[Breaking news|Mission report|Lab result|Reminder]: {0} and [pentaborane|the green gas|boron fumes] do not [mix|get along|make a good team|belong in the same room].",
    };
    private static readonly string[] ExhaustMixed =
    {
        "{0} tried to [toast a fish|warm their paws|dry their fur|light a candle] on a [running rocket engine|pentaborane engine|very green flame]. [It worked too well.|The flame won.|Do not try this at home.]",
        "{0} stood [behind|under|next to|too close to] a running engine to [get a better view|feel the breeze|win a bet|take a selfie]. [The engine did not mind.|It was a short visit.|Science says thanks.]",
    };
    private static readonly string[] CloudMixed =
    {
        "{0} walked into the green cloud [looking for a fish|to prove a point|for a quick nap|on a dare|chasing a laser pointer]. [The cloud won.|It was a one-way trip.|Nobody followed.|The cloud was not impressed.]",
        "{0} held their breath for [nine seconds|almost long enough|one whole minute|as long as a cat can]. The cloud [had all day|was in no hurry|held on longer|had brought snacks].",
        "{0} thought the green cloud was [fog|steam|candyfloss|a very large pillow|a friendly ghost]. It was [not|pentaborane|mostly boron].",
    };
    private static readonly string[] GroundMixed =
    {
        "{0} [napped in|rolled in|licked|dug a hole in|tried to bury something in] the crater. [The crater won.|The crater was still poisonous.|The five-second rule did not apply.]",
        "{0} took [a souvenir|a shiny bolt|a warm pebble|the last good bolt] home from ground zero. [It bit back.|It was not worth it.|It came with extra boron.]",
    };

    private static readonly string[] FireMixed =
    {
        "{0} stood [too close to|next to|right beside] the explosion to [get a better view|warm their paws|toast a fish|win a bet]. [It worked too well.|The fire won.|It was very bright.]",
        "{0} is now [extra crispy|well done|lightly toasted|a small green flash]. [Blame the fuel.|Blame the boron.|The fuel sends its regards.]",
        "{0} tried to [outrun|hug|pounce on|stare down] a fireball. [The fireball won.|Brave, but brief.|Nobody has managed it yet.]",
    };

    // Picks a choice for every [a|b|c]
    private static string Mix(string line)
    {
        var mixed = new StringBuilder(line.Length);
        for (var i = 0; i < line.Length; i++)
        {
            var end = line[i] == '[' ? line.IndexOf(']', i) : -1;
            if (end < 0) { mixed.Append(line[i]); continue; }
            var choices = line.Substring(i + 1, end - i - 1).Split('|');
            mixed.Append(choices[Random.Shared.Next(choices.Length)]);
            i = end;
        }
        return mixed.ToString();
    }
}
