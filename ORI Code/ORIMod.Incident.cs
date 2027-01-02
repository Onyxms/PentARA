using Brutal.ImGuiApi;
using Brutal.Numerics;
using KSA;

namespace PentARA;

// The incident report: after a fire, an explosion or a death it says what failed first, what followed, and what to do better next time.
// The rest of the mod says so (the Tell... methods) where something goes wrong; nothing is worked out twice. It comes up when it is all over, as a strip
// at the bottom of the screen that unfolds into the whole story, and stays until the player closes it.
public partial class Mod
{
    private static bool IncidentReport = true;

    private const double QuietSeconds = 4;           // without anything new, and it is over
    private const double StorySeconds = 60;          // what goes wrong within this time belongs to the same story; a leak or a fire keeps it open for longer
    private const double SameSeconds = 5;            // the same thing again within this time is one line
    private const double SmallestReportKg = 10;      // pentaborane; a nearly empty tank that pops is no incident
    private const double NearMetres = 2000;          // further away than this, nobody asks what became of a dropped stage

    private enum Link { Cause, Leak, Sealed, Fire, Explosion, Hurt, Death }

    private sealed class Happening
    {
        public Link Kind;
        public string Craft = "", How = "";
        public double At, Last, Kg;
        public int Count = 1;
        public bool Whole;                                    // the whole craft exploded, not only some of its tanks
        public readonly List<string> Who = new();
    }

    private sealed class Incident
    {
        public string Craft = "", Place = "";
        public (string Sentence, string Short, string Tip) Why;
        public double Started, Last;
        public readonly double Sealing = SlowLeakRepairSeconds;       // as it was then, also when the level is changed afterwards
        public bool Going, Shown, Unfolded, Closed;
        public readonly List<Happening> Lines = new();
        public readonly HashSet<string> Before = new();       // the craft that were there when it began: everything else is a piece of one of them
        public readonly List<string> Crafts = new();          // those it happened to
        public readonly List<string> Lost = new();
        public readonly HashSet<string> Aboard = new();       // their crews
    }

    private static readonly object _incidentLock = new();
    private static Incident? _incident;
    private static readonly Dictionary<Vehicle, (double At, double Speed)> _landedHard = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Vehicle, (double At, double Speed)> _struck = new();     // by another craft (ORIMod.Collisions.cs)

    private static void ForgetIncident()
    {
        lock (_incidentLock) _incident = null;
        _dumpDeaths.Clear();
        _landedHard.Clear();
        _struck.Clear();
        _flown = null;
    }

    private static Vehicle? _flown;       // the craft the player flies, or flew last: the game lets go of one that is destroyed

    // A stage or another piece that came off and that nobody could fly, with neither the player nor a kitten anywhere near: no reason to interrupt the
    // flight. A booster with a control part, or with its parachutes armed, was meant to come back, so what went wrong with it is always told
    private static bool FarPiece(Vehicle v)
    {
        if (ReferenceEquals(v, _flown) || ReferenceEquals(v, Program.ControlledVehicle) || HasCrew(v) || v.Parts.Controls.NumModules > 0 || OnParachutes(v) || IsIn(_flyable, v) || !(IsIn(_dropped, v) || IsIn(_wreckage, v) || IsIn(_leftBehind, v))) return false;
        var at = v.GetPositionEcl();
        if (Program.GetMainCamera() is { } camera && (camera.PositionEcl - at).Length() < NearMetres) return false;
        if (Universe.CurrentSystem is not { } system) return false;
        foreach (var a in system.All.UnsafeAsList())
            if (a is Vehicle other && !ReferenceEquals(other, v) && (other is KittenEva || ReferenceEquals(other, Program.ControlledVehicle) || HasCrew(other)) && (other.GetPositionEcl() - at).Length() < NearMetres) return false;
        return true;
    }

    // ---------------------------------------------------------------- what the rest of the mod tells it

    private static void TellLeak(Vehicle v, double kg, string why) => Tell(v, Link.Leak, "", kg, "", () => Reason(why, v));
    private static void TellFire(Vehicle v, string why, string? hole = null) => Tell(v, Link.Fire, why == "slow leak" ? "The leak caught fire" : why == "the flare reached the tanks" ? "The dumped fuel set the tanks on fire" : "The tanks caught fire", 0, "", () => Reason(hole ?? why, v));
    private static void TellTankFire(Vehicle v, bool blasted) => Tell(v, Link.Fire, "The spilled pentaborane caught fire", 0, "", () => WhyItBroke(v, VehicleDestructionCause.ExcessiveGForce, blasted));
    private static void TellSealed(Vehicle v, string kitten) => Tell(v, Link.Sealed, "", 0, kitten, null);
    private static void TellHurt(string kitten) => Tell(null, Link.Hurt, "", 0, kitten, null);

    private const string ByDump = "poisoned by the dumped fuel";
    private static readonly List<(string Who, double At)> _dumpDeaths = new();      // those that belong to no report yet

    private static void TellDeath(string kitten, DeathCause cause)
    {
        var how = cause switch
        {
            DeathCause.Blast => "killed by the pressure wave", DeathCause.Fire => "burned", DeathCause.Cloud => "poisoned by the green cloud",
            DeathCause.Leak => "poisoned by the leak", DeathCause.Ground => "poisoned by the ground", _ => "",
        };
        if (cause == DeathCause.Leak && _dumps.Exists(d => d.Boron)) lock (_leaks) if (_leaks.Count == 0) how = ByDump;
        if (how != "") Tell(null, Link.Death, how, 0, kitten, null);       // not an engine that somebody stood behind: that has nothing to do with it
    }

    // An explosion of a tank (part) or of a whole craft. kg: the pentaborane in it. blasted: another explosion did it
    private static void TellExplosion(in ExplosionContext c, double kg, bool blasted)
    {
        if (!IncidentReport || c.Vehicle is not { } v || v is KittenEva) return;
        var cause = c.Cause;
        if (kg >= SmallestReportKg) Tell(v, Link.Explosion, "", kg, "", () => WhyItBroke(v, cause, blasted));
        if (c.Part != null) return;
        lock (_incidentLock)
        {
            if (_incident is not { Closed: false } n || !n.Before.Contains(v.Id) || n.Lost.Contains(v.Id) || (!n.Crafts.Contains(v.Id) && FarPiece(v))) return;
            if (kg < SmallestReportKg && !n.Lines.Exists(l => l.Kind == Link.Explosion && l.Craft == v.Id && Universe.GetElapsedSeconds() - l.Last < SameSeconds))
            {
                if (Universe.GetElapsedSeconds() - n.Last > StorySeconds || v.Parts.Modules.Get<Tank>().Length == 0) return;
                Tell(v, Link.Explosion, "destroyed", 0, "", null);         // a craft without pentaborane that got in the way
            }
            n.Lost.Add(v.Id);
            if (n.Lines.FindLast(l => l.Kind == Link.Explosion && l.Craft == v.Id) is { } line) line.Whole = true;
        }
    }

    // reason: why it began, if this can be the first thing that goes wrong
    private static void Tell(Vehicle? v, Link kind, string how, double kg, string who, Func<(string, string, string)>? reason)
    {
        if (!IncidentReport) return;
        lock (_incidentLock)
        {
            var now = Universe.GetElapsedSeconds();
            var n = _incident;
            if (n != null && (now < n.Started || (now - n.Last > StorySeconds && !n.Going)
                || (v != null && n.Lines.Exists(l => l.Whole && l.Craft == v.Id && now - l.Last > 1))        // it exploded, so this is a new one of the same name
                || (!n.Going && now - n.Last > SameSeconds && n.Lines.TrueForAll(l => l.Kind is Link.Cause or Link.Leak or Link.Sealed))      // that leak ended well: what comes now has its own cause
                || (n.Closed && reason != null && v != null && !n.Crafts.Contains(RootOf(n, v.Id))))) n = null;       // once closed, the same rockets don't open it again
            if (v != null && (n == null || !n.Crafts.Contains(RootOf(n, v.Id))) && FarPiece(v)) return;
            if (n == null)
            {
                if (reason == null || v == null)
                {
                    if (kind == Link.Death && how == ByDump) _dumpDeaths.Add((who, now));
                    return;
                }
                n = _incident = new Incident { Started = now, Place = PlaceOf(v), Why = reason() };
                if (n.Why.Short == "HIT THE WATER") n.Place = $"{v.Parent?.Id}, in the water";
                if (Universe.CurrentSystem is { } system)
                    foreach (var a in system.All.UnsafeAsList())
                        if (a is Vehicle there and not KittenEva) n.Before.Add(there.Id);
                n.Craft = RootOf(n, v.Id);
                // whoever the dumped fuel killed before it set the rocket on fire
                _dumpDeaths.RemoveAll(d => n.Why.Short != "DUMPED FUEL" || now < d.At || now - d.At > StorySeconds);
                if (_dumpDeaths.Count > 0) n.Started = _dumpDeaths[0].At;
                n.Lines.Add(new Happening { Kind = Link.Cause, At = n.Started, Last = n.Started, Craft = n.Craft });
                foreach (var (name, at) in _dumpDeaths) { var death = new Happening { Kind = Link.Death, At = at, Last = at, How = ByDump, Count = 1 }; death.Who.Add(name); n.Lines.Add(death); }
                _dumpDeaths.Clear();
            }
            n.Last = now;
            if (n.Closed) return;

            var craft = v == null ? "" : RootOf(n, v.Id);
            if (v != null)
            {
                if (!n.Crafts.Contains(craft)) n.Crafts.Add(craft);
                foreach (var seat in v.Crew)
                    if (seat.AssignedKittenHash != KeyHash.Zero && Universe.KittenRoster.Find(seat.AssignedKittenHash) is { } kitten) n.Aboard.Add(kitten.Name);
            }
            if (kind == Link.Death && n.Lines.Exists(l => l.Kind == Link.Death && l.Who.Contains(who))) return;
            if (kind == Link.Fire && n.Lines.Exists(l => l.Kind == Link.Fire && l.Craft == craft)) return;      // it spreads

            var same = n.Lines.FindLast(l => l.Kind == kind && l.Craft == craft && l.How == how && now - l.Last < SameSeconds);
            if (same == null) n.Lines.Add(same = new Happening { Kind = kind, At = now, Craft = craft, How = how, Count = 0 });
            same.Last = now;
            same.Count++;
            same.Kg += kg;
            if (who != "" && !same.Who.Contains(who)) same.Who.Add(who);
        }
    }

    // The craft this is, or was a piece of: the game calls the pieces of Vector Vector_1, Vector_2 and so on
    private static string RootOf(Incident n, string id)
    {
        if (n.Before.Contains(id)) return id;
        var root = "";
        foreach (var c in n.Before) if (c.Length > root.Length && id.StartsWith(c + "_", StringComparison.Ordinal)) root = c;
        return root == "" ? id : root;
    }

    private static string PlaceOf(Vehicle v)
    {
        var up = v.GetRadarAltitude();
        return $"{v.Parent?.Id}, {(OnTheGround(v) ? "on the ground" : up < 1000 ? $"{up:F0} m up" : $"{up / 1000:N0} km up")}";
    }

    private static bool OnTheGround(Vehicle v) => v.GetRadarAltitude() <= v.BoundingSphereRadiusBody * 2 + 10;

    // How fast it just came down, or 0 if it did not land hard
    private static double LandedAt(Vehicle v)
    {
        if (_landedHard.TryGetValue(v, out var landed) && Universe.GetElapsedSeconds() - landed.At is >= 0 and < 3) return landed.Speed;
        return OnTheGround(v) && _lastSpeed.TryGetValue(v.Id, out var last) && ReferenceEquals(last.Vehicle, v) && last.Speed >= HardLandingSpeed ? last.Speed : 0;
    }

    private static void RememberLanding(Vehicle v, double speed)
    {
        if (_landedHard.Count > 50) _landedHard.Clear();
        _landedHard[v] = (Universe.GetElapsedSeconds(), speed);
    }

    // Called from the game's physics, several threads at once
    private static void RememberHit(Vehicle? v, double speed)
    {
        if (v == null || !IncidentReport) return;
        var now = Universe.GetElapsedSeconds();
        if (_struck.Count > 50) _struck.Clear();
        _struck.AddOrUpdate(v, (now, speed), (_, last) => now - last.At is >= 0 and < 1 && last.Speed > speed ? last : (now, speed));
    }

    private static double HitAt(Vehicle v) => _struck.TryGetValue(v, out var hit) && Universe.GetElapsedSeconds() - hit.At is >= 0 and < 2 ? hit.Speed : 0;

    private static (string, string, string) Landing(double speed) =>
        (speed < 12 ? $"Hard landing at {speed:F0} m/s" : $"Hit the ground at {speed:F0} m/s", speed < 12 ? "HARD LANDING" : "CRASH", $"Touch down slower than {HardLandingSpeed:F0} m/s.");

    // From the words in the log to words for the player: a sentence, a few words for the strip, and what to do better
    private static (string, string, string) Reason(string why, Vehicle v)
    {
        const string gently = "Fly and land more gently.";
        if (why.StartsWith("landed at ", StringComparison.Ordinal) && double.TryParse(why[10..].Split(' ')[0], out var down)) return Landing(down);
        if (why.Contains("hit by another craft at ", StringComparison.Ordinal))
            return ($"Hit by another craft at {why[(why.IndexOf("craft at ", StringComparison.Ordinal) + 9)..].Split(',')[0]}", "COLLISION", "Come closer more slowly.");
        if (why == "blast") return ("Another explosion close by", "BLAST", "Keep more distance between rockets.");
        if (why == "the flare reached the tanks") return ("Dumped fuel while too slow", "DUMPED FUEL", $"In air, only dump pentaborane above {DumpSafeSpeed:F0} m/s.");
        if (why == "slow leak") return ("A tank was already leaking", "OLD LEAK", "Seal a leak before you do anything else.");      // from a save made before the cause was kept
        if (why == "button in the menu") return ("Somebody pressed LEAK NOW in the PentARA menu", "LEAK NOW", "Don't press that button.");
        if (LandedAt(v) is > 0 and var speed) return Landing(speed);       // that is why a part broke off or hit something
        if (HitAt(v) is > 0 and var hard) return Reason($"hit by another craft at {hard:F1} m/s", v);
        if (why.Contains("broke off beside it", StringComparison.Ordinal)) return ("A part broke off beside the tank", "PART BROKE OFF", gently);
        if (why.Contains("hit at ", StringComparison.Ordinal)) return ("The tank took a hard knock", "HARD KNOCK", gently);
        return ("A tank broke open", "TANK BROKE", gently);
    }

    private static (string, string, string) WhyItBroke(Vehicle v, VehicleDestructionCause cause, bool blasted)
    {
        if (blasted) return Reason("blast", v);
        switch (cause)
        {
            case VehicleDestructionCause.OceanImpact or VehicleDestructionCause.HydrodynamicForces: return ("Hit the water too hard", "HIT THE WATER", "Come down slower, or under parachutes.");
            case VehicleDestructionCause.AerodynamicForces: return ("Torn apart by the air", "TORN APART", "Fly slower in thick air, and keep the nose forward.");
        }
        // when parts break, the game only says that they could not take it. Close to the ground it was the ground
        if (LandedAt(v) is > 0 and var speed) return Landing(speed);
        if (HitAt(v) is > 0 and var hard) return Reason($"hit by another craft at {hard:F1} m/s", v);
        // also what the game gives for its own "explode" command, with nothing anywhere near
        if (cause == VehicleDestructionCause.Collision) return BesideAnother(v) ? ("Ran into another craft", "COLLISION", "Come closer more slowly.") : ("Blown up on command", "BLOWN UP", "Don't do that.");
        if (cause == VehicleDestructionCause.GroundImpact) return ("Hit the ground too hard", "CRASH", $"Touch down slower than {HardLandingSpeed:F0} m/s.");
        return ("A tank broke open", "TANK BROKE", "Fly and land more gently.");
    }

    private static bool BesideAnother(Vehicle v)
    {
        if (Universe.CurrentSystem is not { } system) return false;
        foreach (var a in system.All.UnsafeAsList())
            if (a is Vehicle other and not KittenEva && !ReferenceEquals(other, v) && (other.GetPositionEcl() - v.GetPositionEcl()).Length() < other.BoundingSphereRadiusBody + v.BoundingSphereRadiusBody + 5) return true;
        return false;
    }

    // ---------------------------------------------------------------- the story in words

    private static string Clock(double seconds)
    {
        var tenths = (long)Math.Round(Math.Max(seconds, 0) * 10);
        return $"+{tenths / 600}:{tenths % 600 / 10:00}.{tenths % 10}";
    }

    private static string Names(IReadOnlyList<string> n) => n.Count == 1 ? n[0] : string.Join(", ", n.Take(n.Count - 1)) + " and " + n[^1];
    private static string Some(IReadOnlyList<string> n) => n.Count > 7 ? $"{string.Join(", ", n.Take(6))} and {n.Count - 6} more" : Names(n);
    private static string Kittens(IReadOnlyList<string> n) => n.Count > 2 ? $"{n.Count} kittens" : Names(n);
    private static List<string> DeadOf(Incident n) => n.Lines.Where(l => l.Kind == Link.Death).SelectMany(l => l.Who).ToList();

    private static float4 InkOf(Link kind) => kind switch
    {
        Link.Cause => ConsoleStyle.TextPrimary, Link.Leak or Link.Fire or Link.Hurt => ConsoleStyle.Pending, Link.Sealed => ConsoleStyle.Positive, _ => ConsoleStyle.Danger,
    };

    private static string TextOf(Incident n, Happening l)
    {
        var other = l.Craft != "" && l.Craft != n.Craft;
        string Of(string text) => other ? $"{l.Craft}: {char.ToLowerInvariant(text[0])}{text[1..]}" : text;
        switch (l.Kind)
        {
            case Link.Cause: return n.Why.Sentence;
            case Link.Leak: return Of($"{(l.Count == 1 ? "A tank" : $"{l.Count} tanks")} with {l.Kg:N0} kg of pentaborane started to leak");
            case Link.Sealed: return $"{Names(l.Who)} sealed {(other ? $"the leak on {l.Craft}" : "the leak")}";
            case Link.Fire: return Of(l.How);
            case Link.Hurt: return $"{Kittens(l.Who)} hurt by the blast";
            case Link.Death: return $"{Kittens(l.Who)} {l.How}";
        }
        if (l.How != "") return $"{(other ? l.Craft : "The rocket")} was destroyed";
        var first = ReferenceEquals(n.Lines.Find(x => x.Kind == Link.Explosion && x.Craft == l.Craft), l);
        var what = !first ? $"{(l.Whole ? "The rest" : "Another part")} of {(other ? l.Craft : "it")}" : l.Whole ? (other ? l.Craft : "The rocket") : $"{(l.Count == 1 ? "A tank" : $"{l.Count} tanks")}{(other ? $" of {l.Craft}" : "")}";
        return $"{what} exploded with {l.Kg:N0} kg of pentaborane";
    }

    // Without a leak or a fire that was only there for a moment before everything exploded, or that is in the debris
    private static List<Happening> StoryOf(Incident n) =>
        n.Lines.Where(l => l.Kind is not (Link.Leak or Link.Fire) || !n.Lines.Exists(x => x.Whole && x.Craft == l.Craft && l.At > x.At - 1)).ToList();

    // Everything in the order it happened. Who was hurt and then died is only told once, and a whole row of other rockets in one line
    private static List<(string Time, Link Kind, string Text)> LinesOf(Incident n)
    {
        var dead = DeadOf(n);
        var lines = new List<(double At, Link Kind, string Text)>();
        var story = StoryOf(n);
        var many = new Dictionary<Link, List<Happening>>();
        foreach (var kind in new[] { Link.Leak, Link.Fire, Link.Explosion })
        {
            var others = story.Where(l => l.Kind == kind && l.Craft != n.Craft).ToList();
            if (others.Select(l => l.Craft).Distinct().Count() > 2) many[kind] = others;
        }
        foreach (var l in story)
        {
            if (l.Craft != n.Craft && many.TryGetValue(l.Kind, out var row))
            {
                if (!ReferenceEquals(l, row[0])) continue;
                var rockets = $"{row.Select(x => x.Craft).Distinct().Count()} other rockets";
                lines.Add((l.At, l.Kind, l.Kind switch { Link.Leak => $"{rockets} started to leak", Link.Fire => $"{rockets} caught fire", _ => $"{rockets} exploded with {row.Sum(x => x.Kg):N0} kg of pentaborane in all" }));
                continue;
            }
            var told = l;
            if (l.Kind == Link.Hurt)
            {
                told = new Happening { Kind = l.Kind, At = l.At };
                told.Who.AddRange(l.Who.Where(w => !dead.Contains(w)));
                if (told.Who.Count == 0) continue;
            }
            lines.Add((l.At, l.Kind, TextOf(n, told)));
        }
        if (lines.Count > 12)
        {
            lines.RemoveRange(8, lines.Count - 11);
            lines.Insert(8, (lines[7].At, Link.Cause, "and more of the same"));
        }
        return lines.Select(l => (Clock(l.At - n.Started), l.Kind, l.Text)).ToList();
    }

    // The boxes of the strip: every kind of thing once, five at the most
    private static List<(string Head, string Under, Link Kind)> StepsOf(Incident n)
    {
        var steps = new List<(string Head, string Under, Link Kind)> { (n.Why.Short, "failed first", Link.Cause) };
        foreach (var l in StoryOf(n))
        {
            if (l.Kind is not (Link.Leak or Link.Sealed or Link.Fire or Link.Explosion) || steps.Exists(x => x.Kind == l.Kind)) continue;
            var crafts = n.Lines.Where(x => x.Kind == Link.Explosion).Select(x => x.Craft).Distinct().Count();
            steps.Add((l.Kind switch { Link.Leak => "LEAK", Link.Sealed => "SEALED", Link.Fire => "FIRE", _ => crafts > 1 ? $"{crafts} EXPLOSIONS" : "EXPLOSION" }, Clock(l.At - n.Started), l.Kind));
        }
        var dead = DeadOf(n);
        var hurt = n.Lines.Where(l => l.Kind == Link.Hurt).SelectMany(l => l.Who).Distinct().Count();
        if (dead.Count + hurt > 0 && steps.Count > 4) steps.RemoveAll(x => x.Kind == Link.Sealed);
        if (dead.Count > 0) steps.Add(($"{dead.Count} KITTEN{(dead.Count == 1 ? "" : "S")} LOST", Clock(n.Lines.FindLast(l => l.Kind == Link.Death)!.Last - n.Started), Link.Death));
        else if (hurt > 0) steps.Add(($"{hurt} KITTEN{(hurt == 1 ? "" : "S")} HURT", Clock(n.Lines.FindLast(l => l.Kind == Link.Hurt)!.Last - n.Started), Link.Hurt));
        return steps;
    }

    private static List<string> LostIn(Incident n)
    {
        var lost = new List<string>();
        if (n.Lost.Count > 0) lost.Add(Some(n.Lost));
        var damaged = n.Lines.Where(l => l.Kind == Link.Explosion && !n.Lost.Contains(l.Craft)).Select(l => l.Craft).Distinct().ToList();
        if (damaged.Count > 0) lost.Add($"Parts of {(damaged.Count < 3 ? Names(damaged) : $"{damaged.Count} {(n.Lost.Count > 0 ? "other " : "")}rockets")}");
        var dead = DeadOf(n);
        if (dead.Count > 0) lost.Add($"{dead.Count} kitten{(dead.Count == 1 ? "" : "s")}: {Some(dead)}");
        if (lost.Count == 0) lost.Add("Nothing, this time");
        return lost;
    }

    private static List<string> TipsOf(Incident n)
    {
        var tips = new List<string> { n.Why.Tip };
        var story = StoryOf(n);
        var leak = story.Find(l => l.Kind == Link.Leak);
        if (leak != null && story.Find(l => l.Kind == Link.Fire && l.Craft == leak.Craft && l.At >= leak.At) is { } fire)
        {
            var time = fire.At - leak.At;
            tips.Add(time > n.Sealing ? $"A kitten had {time:F0} seconds to seal the leak. It takes {n.Sealing:F0}." : $"The fire came after {time:F0} seconds. Too soon to seal the leak: run.");
        }
        return tips;
    }

    // ---------------------------------------------------------------- the window

    // How low a window between these two sides may reach without covering the game's own windows (the crew, the engines, the
    // autopilot), wherever the player has put them
    private static float AboveTheControls(float left, float right, float height, float gap)
    {
        var low = height * 0.74f;
        foreach (var canvas in GaugeCanvas.AllCanvases)
        {
            if (!canvas.Enabled || !canvas.IsContextVisible()
                || (ReferenceEquals(canvas, Program.CrewPortraitsCanvas) && (!GameSettings.ShowCrewPortraitCameras() || !CrewPortraitPanel.HasOccupants))
                || (ReferenceEquals(canvas, Program.BurnCanvas) && ((object?)Program.ActiveBurn == null || Program.GetCameraMode() != CameraMode.Map))) continue;
            float2 from = canvas.GetPixelsMin(), size = canvas.GetPixelsSize();
            if (from.Y > height * 0.45f && from.X < right && from.X + size.X > left) low = Math.Min(low, from.Y - gap);
        }
        return low;
    }

    private static void UpdateIncident(Incident n, double now)
    {
        bool Mine(string id) { lock (_incidentLock) return n.Crafts.Contains(RootOf(n, id)); }
        var going = false;
        lock (_leaks) foreach (var l in _leaks) if (l.Part.Tree?.OwningVehicle is { } v) going |= Mine(v.Id);
        lock (_burning) foreach (var id in _burning.Keys) going |= Mine(id);
        n.Going = going;

        // the game itself says who died inside a craft
        foreach (var name in n.Aboard.ToArray())
        {
            if (Universe.KittenRoster.Find(name) is not { Kia: true }) continue;
            Tell(null, Link.Death, "died on board", 0, name, null);
            n.Aboard.Remove(name);
        }

        if (n.Shown || now < n.Last || now - n.Last < QuietSeconds) return;
        if (going && n.Lost.Count == 0) return;                                                                      // it still leaks or burns: not over
        n.Shown = n.Lines.Exists(l => l.Kind is Link.Fire or Link.Explosion or Link.Death);        // of a leak alone nothing came
    }

    private void DrawIncident()
    {
        Incident? n;
        lock (_incidentLock) n = _incident;
        if (n == null || !IncidentReport) return;
        UpdateIncident(n, Universe.GetElapsedSeconds());
        if (n.Closed || !n.Shown) return;

        var s = Unit;
        var screen = ImGui.GetMainViewport();
        var wide = Math.Min(1010 * s, screen.Size.X - 24 * s);
        var pad = ConsoleStyle.ContentPaddingPx * 1.5f;
        const float strip = 52;

        List<(string Time, Link Kind, List<string> Text)> lines = new();
        List<string> lost = new(), tips = new();
        float left = (wide - pad * 2) * 0.59f, words = 76 * s + ImGui.GetFontSize() * 1.1f, step = ImGui.GetFontSize() + ImGui.GetStyle().ItemSpacing.Y;
        var size = new float2(wide, ConsoleStyle.TitlebarHeight + pad * 2 + strip * s);
        if (n.Unfolded)
        {
            var right = wide - pad * 2 - left - 20 * s;
            foreach (var (time, kind, text) in LinesOf(n)) lines.Add((time, kind, Wrap(text, left - words - 4 * s)));
            foreach (var x in LostIn(n)) lost.AddRange(Wrap(x, right - 4 * s));
            foreach (var x in TipsOf(n)) tips.AddRange(Wrap(x, right - 4 * s));
            var rows = Math.Max(lines.Sum(l => l.Text.Count) + 1, lost.Count + tips.Count + 2.3f);
            size.Y += ConsoleStyle.FooterHeight + 14 * s + (rows + 0.6f) * step;
        }

        // above the game's controls while a craft is being flown
        var at = screen.Pos + new float2(screen.Size.X * 0.5f, Program.ControlledVehicle == null ? screen.Size.Y - 34 * s : AboveTheControls((screen.Size.X - wide) * 0.5f, (screen.Size.X + wide) * 0.5f, screen.Size.Y, 8 * s));
        ImGui.SetNextWindowPos(at, ImGuiCond.Always, new float2(0.5f, 1));
        var open = true;
        if (ConsoleStyle.BeginWindow(n.Unfolded ? "PentARA incident" : "PentARA incident strip", "INCIDENT REPORT", "PNT-B5", n.Craft, ref open, size,
                ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoFocusOnAppearing, ImGuiCond.Always))
        {
            try
            {
                ConsoleStyle.PushWidgetStyle();
                try
                {
                    var body = ConsoleStyle.CurrentLayout.BodyPos + new float2(pad, pad);
                    var room = wide - pad * 2;
                    var button = new float2(94 * s, ConsoleStyle.FrameHeightPx);
                    ConsoleStyle.BeginBody("strip", body, new float2(room, (strip + 2) * s), ImGuiWindowFlags.NoScrollbar);
                    DrawChain(StepsOf(n), body, n.Unfolded ? room : room - button.X - 18 * s, strip * s, s);
                    if (!n.Unfolded)
                    {
                        ImGui.SetCursorScreenPos(body + new float2(room - button.X, (strip * s - button.Y) / 2));
                        if (ConsoleWidgets.PrimaryButton("DETAILS", button)) n.Unfolded = true;
                    }
                    ConsoleStyle.EndBody();
                    if (lines.Count > 0)
                    {
                        body.Y += (strip + 14) * s;
                        var tall = size.Y - ConsoleStyle.TitlebarHeight - ConsoleStyle.FooterHeight - pad * 2 - (strip + 14) * s;
                        ConsoleStyle.BeginBody("story", body, new float2(left, tall), ImGuiWindowFlags.NoScrollbar);
                        ConsoleWidgets.RegionHeader("What happened");
                        foreach (var (time, kind, text) in lines) DrawHappening(time, kind, text, words, s);
                        ConsoleStyle.EndBody();
                        ConsoleStyle.BeginBody("lost", body + new float2(left + 20 * s, 0), new float2(room - left - 20 * s, tall), ImGuiWindowFlags.NoScrollbar);
                        ConsoleWidgets.RegionHeader("Lost");
                        foreach (var x in lost) PlainText(x, ConsoleStyle.TextPrimary);
                        ImGui.Dummy(new float2(0, 2 * s));
                        ConsoleWidgets.RegionHeader("Next time");
                        foreach (var x in tips) PlainText(x, ConsoleStyle.TextPrimary);
                        ConsoleStyle.EndBody();

                        ConsoleStyle.BeginFooter();
                        ConsoleStyle.FooterStatus(n.Place.ToUpperInvariant(), false);
                        ConsoleStyle.FooterRightAlign(button.X);
                        if (ConsoleWidgets.PrimaryButton("LESS", button)) n.Unfolded = false;
                        ConsoleStyle.EndFooter();
                    }
                }
                finally { ConsoleStyle.PopWidgetStyle(); }
            }
            finally { ConsoleStyle.EndWindow(); }
        }
        if (!open) n.Closed = true;
    }

    // Time, a mark in the colour of what it was, and what happened
    private static void DrawHappening(string time, Link kind, List<string> text, float words, float s)
    {
        var at = ImGui.GetCursorScreenPos();
        var tall = ImGui.GetFontSize();
        PlainText(time, ConsoleStyle.TextMuted);
        ImGui.GetWindowDrawList().AddRectFilled(at + new float2(76 * s, tall * 0.2f), at + new float2(76 * s + tall * 0.62f, tall * 0.82f), Ink(InkOf(kind)));
        for (var i = 0; i < text.Count; i++)
        {
            ImGui.SetCursorScreenPos(at + new float2(words, i * (tall + ImGui.GetStyle().ItemSpacing.Y)));
            PlainText(text[i], kind is Link.Explosion or Link.Death ? ConsoleStyle.Danger : ConsoleStyle.TextPrimary);
        }
    }

    // The boxes from left to right, with arrows between them
    private static void DrawChain(List<(string Head, string Under, Link Kind)> steps, float2 at, float wide, float tall, float s)
    {
        var list = ImGui.GetWindowDrawList();
        var gap = 28 * s;
        var box = new float2((wide - gap * (steps.Count - 1)) / steps.Count, tall);
        for (var i = 0; i < steps.Count; i++)
        {
            var ink = InkOf(steps[i].Kind);
            list.AddRectFilled(at, at + box, Ink(ConsoleStyle.Inset));
            list.AddRect(at, at + box, Ink(steps[i].Kind == Link.Cause ? ConsoleStyle.TextMuted : ink));
            list.AddRectFilled(at, at + new float2(box.X, 3 * s), Ink(ink));
            Middle(steps[i].Head, 0.21f, ConsoleStyle.TextPrimary);
            Middle(steps[i].Under, 0.58f, ConsoleStyle.TextMuted);
            at.X += box.X;
            if (i == steps.Count - 1) break;
            var y = at.Y + tall / 2;
            list.AddLine(new float2(at.X + 4 * s, y), new float2(at.X + gap - 11 * s, y), Ink(ConsoleStyle.TextLabel), 1.5f * s);
            list.AddTriangleFilled(new float2(at.X + gap - 12 * s, y - 5 * s), new float2(at.X + gap - 4 * s, y), new float2(at.X + gap - 12 * s, y + 5 * s), Ink(ConsoleStyle.TextLabel));
            at.X += gap;
        }

        // on a narrow screen the last word goes
        void Middle(string text, float down, float4 color)
        {
            while (text.Contains(' ') && ImGui.CalcTextSize(text).X > box.X - 6 * s) text = text[..text.LastIndexOf(' ')];
            list.AddText(at + new float2((box.X - ImGui.CalcTextSize(text).X) / 2, tall * down), Ink(color), text);
        }
    }

    private static List<string> Wrap(string text, float room)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' '))
        {
            var more = line == "" ? word : line + " " + word;
            if (line != "" && ImGui.CalcTextSize(more).X > room) { lines.Add(line); line = word; }
            else line = more;
        }
        lines.Add(line);
        return lines;
    }

    // ---------------------------------------------------------------- for the test bridge

    private static BridgeReply IncidentReply(BridgeRequest command)
    {
        lock (_incidentLock)
        {
            if (_incident is not { } n) return Done(new() { ["report"] = false });
            n.Unfolded = command.Flag("details", n.Unfolded);
            n.Closed |= command.Flag("close", false);
            return Done(new()
            {
                ["report"] = true, ["craft"] = n.Craft, ["place"] = n.Place, ["on_screen"] = n.Shown && !n.Closed, ["still_going"] = n.Going,
                ["strip"] = StepsOf(n).Select(x => $"{x.Head} ({x.Under})").ToList(), ["lines"] = LinesOf(n).Select(l => $"{l.Time} {l.Text}").ToList(),
                ["lost"] = LostIn(n), ["tips"] = TipsOf(n),
            });
        }
    }
}
