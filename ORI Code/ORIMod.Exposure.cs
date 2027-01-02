using Brutal.Numerics;
using KSA;

namespace PentARA;

// Exposure: how a kitten's dose is named and announced, what a suit and past exposure do to it, the shape of the
// danger zone behind a nozzle, and what the game says when a kitten does not make it.
public partial class Mod
{
    // ---- messages on screen, each with its own switch in the menu ----
    private static bool ExposureWarnings = true;             // the first warning, while there is still time to move away
    private static bool CriticalWarnings = true;             // the last one
    private static bool DeathMessages = true;                // off = a kitten that dies of poisoning is not announced at all
    private static double WarningDose = 0.25;
    private static double CriticalDose = 0.6;

    // ---- protection (off until switched on in the menu) ----
    private static bool SuitProtectionEnabled = false;
    private static double SuitProtection = 0.5;              // share of the poison a kitten's EVA suit keeps out, 0 to 0.95
    private static bool LifetimeExposureEnabled = false;     // past exposure makes a kitten more vulnerable
    private static double LifetimeEffect = 0.5;              // 0.5 = each full lethal dose taken over a lifetime adds 50% to every later dose

    // ---- shape of the danger zone ----
    private static bool DirectionalExhaust = false;          // false = the same radius all round the nozzle
    private static double ExhaustReach = 1.5;                // times the radius, straight down the exhaust
    private static double ExhaustSideReach = 0.3;            // times the radius, beside and behind the nozzle
    private static double ExhaustConeDegrees = 25;           // half-angle of the full-strength part

    private static bool SpecialDeathMessages = true;

    internal enum ExposureLevel { Safe, Warning, Critical, Fatal }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _lifetime = new();          // kitten -> doses taken in total (1 = one lethal dose)
    private readonly Dictionary<string, ExposureLevel> _announced = new();         // the worst level already announced, until the kitten is safe again

    private static ExposureLevel LevelOf(double dose) =>
        dose >= 1 ? ExposureLevel.Fatal : dose >= CriticalDose ? ExposureLevel.Critical : dose >= WarningDose ? ExposureLevel.Warning : ExposureLevel.Safe;

    // What multiplies every dose this kitten takes
    private static double Vulnerability(string id)
    {
        var v = Susceptibility(id);
        if (SuitProtectionEnabled) v *= 1 - Math.Clamp(SuitProtection, 0, 0.95);
        if (LifetimeExposureEnabled && _lifetime.TryGetValue(id, out var past)) v *= 1 + LifetimeEffect * Math.Min(past, 3);   // three lethal doses is as bad as it gets
        return v;
    }

    // ---- what the levels do, beyond a warning ----
    private static bool ExposureLevelsMatter = false;
    private static double LifetimeFadeDays = 0;              // days without poison until one lethal dose is forgotten, 0 = never

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, double> _savedDoses = new();   // the doses right now, for a save
    private static readonly Dictionary<string, double> _dosesToRestore = new();   // from the save that was just loaded
    private readonly Dictionary<string, double> _trend = new();   // dose per second, for the panel

    // A poisoned kitten gets better more slowly: at half speed from Warning, at a fifth from Critical
    private static double RecoveryAt(double dose) => !ExposureLevelsMatter ? 1 : LevelOf(dose) switch
    {
        ExposureLevel.Safe => 1,
        ExposureLevel.Warning => 0.5,
        _ => 0.2,
    };

    private static void FadeLifetime(double step)
    {
        if (LifetimeFadeDays <= 0 || !LifetimeExposureEnabled) return;
        foreach (var (id, past) in _lifetime)
        {
            var left = past - step / (LifetimeFadeDays * 86400);
            if (left > 0) _lifetime[id] = left; else _lifetime.TryRemove(id, out _);
        }
    }

    // How long until this kitten dies or is well again, in words
    private string Outlook(string id, double dose)
    {
        if (!_trend.TryGetValue(id, out var perSecond) || Math.Abs(perSecond) < 1e-5 || dose >= 1) return "";
        return perSecond > 0 ? $", {Math.Max((1 - dose) / perSecond, 0):F0} s to live" : ", recovering";
    }

    private void Announce(string id, double dose)
    {
        NoteSmell(id, dose);
        var level = LevelOf(dose);
        _announced.TryGetValue(id, out var before);
        if (level == ExposureLevel.Safe) { if (dose <= 0) _announced.Remove(id); return; }
        if (level <= before) return;
        _announced[id] = level;
        _toWarn[id] = level;   // shown together with the others, see ShowWarnings
    }

    private readonly HashSet<string> _onSite = new();          // kittens on contaminated ground, so each visit is announced once
    private readonly List<string> _toWarnGround = new();       // kittens that walked onto it since the last warning on screen

    // Contaminated ground looks like any other ground, so stepping onto it is announced before it has done much harm
    private void NoteGround(string id, double rate)
    {
        if (rate <= 0) { _onSite.Remove(id); _toWarnGround.Remove(id); }
        else if (rate > 0.02 && _onSite.Add(id)) _toWarnGround.Add(id);   // not for a paw over the very edge
    }

    private readonly Dictionary<string, ExposureLevel> _toWarn = new();   // kittens that got worse since the last warning on screen
    private long _lastWarning;
    private const long WarningGapMs = 3000;

    // One line per level however many kittens there are, and not more often than every few seconds, or a single cloud
    // over a crowded launch site fills the screen
    private void ShowWarnings(long now)
    {
        if (_toWarn.Count == 0 && _toWarnGround.Count == 0) return;
        if (now - _lastWarning < WarningGapMs) return;
        try
        {
            foreach (var level in new[] { ExposureLevel.Critical, ExposureLevel.Warning })
            {
                var names = _toWarn.Where(w => w.Value == level).Select(w => w.Key).ToList();   // the dead have a message of their own
                if (names.Count > 0 && level == ExposureLevel.Warning) PlayChime();   // has a switch of its own, also with the message off
                if (names.Count == 0 || !(level == ExposureLevel.Critical ? CriticalWarnings : ExposureWarnings)) continue;
                var who = Together(names);
                TimedAlert.CreateWarning(level == ExposureLevel.Critical ? $"{who}: CRITICAL pentaborane exposure" : $"{who}: pentaborane exposure, move away", 6);
                _lastWarning = now;
            }
            if (_toWarnGround.Count > 0 && ExposureWarnings)
            {
                TimedAlert.CreateWarning($"{Together(_toWarnGround)}: standing on contaminated ground, move away", 6);
                _lastWarning = now;
            }
        }
        catch (Exception e) { Log($"exposure warning error: {e.Message}"); }
        _toWarn.Clear();
        _toWarnGround.Clear();
    }

    private static string Together(List<string> names) => names.Count <= 3 ? string.Join(", ", names) : $"{names[0]}, {names[1]} and {names.Count - 2} others";

    // ---------------------------------------------------------------- danger zone

    internal readonly record struct ToxicNozzle(double3 Position, double3 Exhaust, double Reach = 1, Part? Engine = null, double Splash = 0);   // Exhaust: unit vector, the way the flame goes. Reach: 1, or more for a worse exhaust

    // A flame that hits the ground spreads out over it, to all sides: standing beside a rocket on its pad is no safer than standing in its exhaust.
    // height: metres from the nozzle to the ground. down: 1 = it points straight at the ground, 0 = along it. Returns 1 for a full splash, 0 for none.
    private const double SplashFull = 10, SplashNone = 60;
    internal static double SplashAt(double height, double down) =>
        down < 0.2 ? 0 : Math.Clamp((SplashNone - Math.Max(height, 0) / down) / (SplashNone - SplashFull), 0, 1);

    // How far the poison reaches in a direction, as a share of the radius. cos = 1 straight down the exhaust.
    private static double ReachFactor(double cos, double splash = 0)
    {
        if (!DirectionalExhaust) return 1;
        var angle = Math.Acos(Math.Clamp(cos, -1, 1)) * 180 / Math.PI;
        // full reach inside the cone, easing to the side reach over the next 35 degrees
        var t = Math.Clamp((angle - ExhaustConeDegrees) / 35, 0, 1);
        t = t * t * (3 - 2 * t);
        var plume = ExhaustReach + (ExhaustSideReach - ExhaustReach) * t;
        if (splash > 0) plume = Math.Max(plume, splash * Math.Clamp((cos + 0.5) / 0.3, 0, 1));      // along the ground, not up past the rocket
        return Math.Max(plume, 0.01);
    }

    // Distance from a nozzle as the poison sees it: shorter in the exhaust, longer beside it
    private static double ToxicDistance(double3 kitten, in ToxicNozzle nozzle)
    {
        var to = kitten - nozzle.Position;
        var d = to.Length();
        if (!DirectionalExhaust || d < 1e-6) return d / nozzle.Reach;
        return d / nozzle.Reach / ReachFactor(double3.Dot(to, nozzle.Exhaust) / d, nozzle.Splash);
    }

    // ---------------------------------------------------------------- last words

    // What did it. Decides which messages fit.
    internal enum DeathCause { Exhaust, Cloud, Ground, Fire, Blast, Leak }

    // The game's "... was killed in action!" is replaced by one of these, with {0} for the kitten's name.
    // (or by a message with parts that change, see ORIMod.MixedDeaths.cs). Newer ones are in a file per version, see ORIMod.MoreMessages.cs.
    // To add one, write a whole sentence in the list it fits. Keep it to one line on screen (about 90 characters).
    private static readonly string[] AnyDeath =
    {
        "{0} inhaled too much nasty green gas, I wonder who is responsible...",
        "{0} has used up all nine lives in one breath.",
        "{0} thought the green gas was catnip. It was not catnip.",
        "{0} was killed by curiosity. The coroner also found pentaborane.",
        "{0} found out why nobody uses this fuel any more.",
        "{0} would like to speak to whoever picked the fuel. {0} can't, but would like to.",
        "{0} failed the sniff test.",
        "{0} has been promoted to cautionary tale.",
        "{0} skipped the safety briefing. There was cake, too.",
        "{0} turned a lovely shade of green, then stopped turning anything.",
        "{0} ignored the smell of sour milk. That was the warning.",
        "{0} is no longer taking questions about the green smoke.",
        "{0} read the safety data sheet. Sadly, only the first page.",
        "{0} discovered the secret ingredient. It was boron.",
        "{0} took one for the team. The team had asked them not to.",
        "{0} wanted to go out in a blaze of glory, and got a puff of boron.",
        "{0} has left four tiny boots to fill.",
        "{0} was curious. Curiosity remains undefeated.",
        "{0} now knows why the ground crew stands so far away.",
        "{0} was told to hold their breath. Nobody said for how long.",
    };
    private static readonly string[] ExhaustDeath =
    {
        "{0} stood behind the rocket. The rocket did not mind.",
        "{0} wanted a closer look at the pretty green flame. It was very pretty.",
        "{0} has been thoroughly toasted, and lightly seasoned with boron.",
        "{0} asked what the warning sign said. It said \"don't stand here\".",
        "{0} tried to warm their paws on a rocket engine.",
        "{0} chased the green light. It was not a laser pointer.",
        "{0} tried to roast a marshmallow on the engine. The marshmallow is fine.",
        "{0} gave the rocket a head start of zero metres.",
        "{0} checked whether the engine was on. It was.",
        "{0} knocked the engine switch off the table. It landed on ON.",
    };
    private static readonly string[] CloudDeath =
    {
        "{0} mistook a poison cloud for fog.",
        "{0} walked into the green cloud to see if it was still poisonous. Good news for science!",
        "{0} held their breath for almost long enough.",
        "{0} was killed by what used to be a perfectly good rocket.",
        "{0} brought a fish to a gas fight.",
        "{0} took a deep breath to calm down. It worked, in a way.",
        "{0} waited for the cloud to pass. The cloud had no plans.",
        "{0} fell asleep in the green fog. It is a very long nap.",
        "{0} asked if it was meant to smell like that. It was.",
    };
    private static readonly string[] GroundDeath =
    {
        "{0} rolled around on ground zero. Classic cat, terrible timing.",
        "{0} licked the crater.",
        "{0} thought the danger was over. The ground disagreed.",
        "{0} used the crater as a litter box. The crater won.",
        "{0} believed the five-second rule applied to craters.",
        "{0} took a souvenir from ground zero. It took them back.",
        "{0} found a warm spot to nap. It was warm for a reason.",
        "{0} went back for the good pieces. There were no good pieces.",
    };
    // The fire was faster than the poison, so none of the jokes about breathing it in fit here
    private static readonly string[] FireDeath =
    {
        "{0} was briefly the brightest kitten in the program.",
        "{0} has been cooked evenly on all sides.",
        "{0} wondered how hot the fire was. Very.",
        "{0} always wanted to be a star. It lasted about a second.",
        "{0} had front row seats to the explosion. The row was too far forward.",
        "{0} had a suit rated for space. Not for this.",
        "{0} found the warmest spot on the launch site.",
        "{0} is now a warm glow in all our hearts.",
        "{0} did not have time for last words.",
        "{0} reached the fireball before the poison could. A small victory.",
    };
    // The pressure wave was faster than the poison or the fire
    private static readonly string[] BlastDeath =
    {
        "{0} felt the blast before hearing it.",
        "{0} was standing a little too close to the science.",
        "{0} flew further than the rocket did.",
        "{0} learned that pressure is force over area. All of the area.",
        "{0} wanted to see the launch up close. Too close.",
        "{0} was thrown clear of the explosion, and then of everything else.",
    };
    private const string PlainBlastDeath = "{0} was killed by the blast!";
    private const string PlainFireDeath = "{0} was caught in the fireball!";
    private const string PlainDeath = "{0} was killed by pentaborane poisoning!";
    private const double SpecialDeathChance = 0.5;
    private const double FittingDeathChance = 0.6;   // of those: about what did it; the rest are about pentaborane in general
    private static readonly Queue<string> _toldDeaths = new();   // the last ones, so that they do not come back straight away

    private static string DeathMessage(string kitten, DeathCause cause)
    {
        var line = cause switch { DeathCause.Fire => PlainFireDeath, DeathCause.Blast => PlainBlastDeath, _ => PlainDeath };
        if (SpecialDeathMessages && Random.Shared.NextDouble() < SpecialDeathChance)
        {
            // the fire and the blast were faster than the poison, so the jokes about breathing it in do not fit there
            var fitting = cause is DeathCause.Fire or DeathCause.Blast || Random.Shared.NextDouble() < FittingDeathChance;
            line = Mix(Fresh(fitting ? DeathLines(cause) : AnyLines(), _toldDeaths, 12));
        }
        return line.Replace("{0}", kitten);
    }
}
