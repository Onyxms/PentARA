// Clears away old wreckage, for players whose game slows down when a lot of it lies around. Off by default.
// KSA itself only makes room while something is breaking up, or when the player presses Clear Debris.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using KSA;

namespace PentARA;

public partial class Mod
{
    private static bool ClearOldDebris = false;
    private static double DebrisMinutes = 5;       // game time, so a paused game clears nothing

    private const int MaxClearedAtOnce = 5;        // per look, to spread the work after a big crash
    private const long DebrisLookMs = 1000;
    private const long DebrisNoteMs = 60000;       // how often the log says why pieces stay

    // Pieces that broke off in a crash. The game calls only the loose scraps of an explosion debris, and these ordinary vehicles.
    // The vehicles themselves, not their names: a new craft can get the name of a wreck. Kept with the save by name.
    private static readonly HashSet<Vehicle> _wreckage = new(ReferenceEqualityComparer.Instance);

    // Pieces that came off a craft on purpose: stages, fairings, panels. Only the useless ones are cleared. Kept with the save too.
    private static readonly HashSet<Vehicle> _dropped = new(ReferenceEqualityComparer.Instance);

    // The other half of every separation. Mostly the craft that flies on, but a rocket built from the bottom up leaves its stage behind here. Never cleared.
    private static readonly HashSet<Vehicle> _leftBehind = new(ReferenceEqualityComparer.Instance);

    // What could be flown, or came down on parachutes, when it began to break up, and the pieces of it (for the incident report)
    private static readonly HashSet<Vehicle> _flyable = new(ReferenceEqualityComparer.Instance);
    private static bool _breaking;        // the game is taking a craft apart right now

    // When a craft last let go of something on purpose, or was let go. Its own ring or stage often touches it in the first moments
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Vehicle, object> _partedAt = new();
    private const double PartingSeconds = 3;

    private readonly Dictionary<string, double> _debrisSince = new();   // debris -> when it was first seen
    private readonly List<Vehicle> _debris = new();
    private readonly HashSet<string> _debrisNow = new();
    private readonly HashSet<Vehicle> _followed = new(ReferenceEqualityComparer.Instance);   // what the cameras look at
    private long _lastDebrisLook, _lastDebrisNote;

    private static void InstallDebrisPatch(Harmony harmony)
    {
        try
        {
            // the one of the two that does the work: the other calls it
            var split = AccessTools.GetDeclaredMethods(typeof(Vehicle)).Find(m => m.Name == "Split" && m.GetParameters() is { Length: > 0 } p && p[0].ParameterType.Name == "Connection");
            if (split == null) { Log("separation patch: could not find Vehicle.Split"); return; }
            harmony.Patch(split, postfix: new HarmonyMethod(AccessTools.Method(typeof(Mod), nameof(SplitPostfix))));
            Log("separation patch installed");
        }
        catch (Exception e) { Log($"separation patch failed: {e}"); }
    }

    // Every way a piece can come off ends here. What comes off a wreck is wreckage as well.
    private static void SplitPostfix(Vehicle __instance, Vehicle? __result)
    {
        if (__result == null) return;
        if (!_breaking) { object now = Universe.GetElapsedSeconds(); _partedAt.AddOrUpdate(__instance, now); _partedAt.AddOrUpdate(__result, now); }
        bool fromWreck;
        lock (_wreckage) fromWreck = _wreckage.Contains(__instance);
        if (fromWreck) RememberWreckage(__result);
        else Remember(_dropped, __result);
        if (_breaking && IsIn(_flyable, __instance)) Remember(_flyable, __result);
        lock (_leftBehind) _leftBehind.RemoveWhere(v => v.IsDisposed);
        Remember(_leftBehind, __instance);
    }

    private static bool JustParted(Vehicle? v) => v != null && _partedAt.TryGetValue(v, out var at) && Universe.GetElapsedSeconds() - (double)at is >= 0 and < PartingSeconds;

    private static bool IsIn(HashSet<Vehicle> list, Vehicle v) { lock (list) return list.Contains(v); }

    private static bool HasCrew(Vehicle v)
    {
        foreach (var seat in v.Crew) if (seat.AssignedKittenHash != KeyHash.Zero) return true;
        return false;
    }

    // Every piece, also with the option off, so that switching it on later works for what already lies around
    private static void RememberWreckage(Vehicle? piece) => Remember(_wreckage, piece);

    private static void Remember(HashSet<Vehicle> list, Vehicle? piece)
    {
        if (piece == null || piece.IsDisposed || piece is KittenEva) return;
        lock (list) list.Add(piece);
    }

    // Dropped with its parachutes armed or open: somebody wants it back, like a Shuttle booster, and it needs no control part for that. Staging arms
    // them, and a stage that was left behind cannot be given orders any more. Torn ones count too, cut ones do not: they have done their work
    private static bool OnParachutes(Vehicle v)
    {
        if (!v.IsDebris) foreach (var chute in v.Parts.Modules.Get<Parachute>()) if (chute.State is not (ChuteState.Stowed or ChuteState.Cut)) return true;
        return false;
    }

    // Broke off, and nobody is in it, can fly it or wants it back: the same rule the game has for debris, and parachutes
    private static bool IsAbandoned(Vehicle v)
    {
        // counted here, not HasControlModule: that is true for every scrap while "Override Is Controllable" is on (physics debug window)
        if (v.IsDisposed || v.Parts.Controls.NumModules > 0 || ReferenceEquals(v, Program.ControlledVehicle)) return false;
        return !HasCrew(v) && !(OnParachutes(v) && v.Parts.Parts.Length > 1);        // a loose parachute is only scrap
    }

    // Main engines and RCS thrusters, working or not
    private static bool HasPropulsion(Vehicle v) =>
        v.Parts.Modules.Get<EngineController>().Length > 0 || v.Parts.Modules.Get<ThrusterController>().Length > 0;

    // Dropped on purpose, and no use to anyone: a fairing or a panel, not a spent stage
    private static bool IsJunk(Vehicle v) =>
        IsAbandoned(v) && !HasPropulsion(v) && v.Parts.Modules.Get<Tank>().Length == 0;

    private static void CollectPieces(HashSet<Vehicle> list, Func<Vehicle, bool> counts, List<Vehicle> into)
    {
        lock (list)
        {
            if (list.Count == 0) return;
            list.RemoveWhere(v => v.IsDisposed);
            foreach (var piece in list) if (!piece.IsDebris && counts(piece) && !into.Contains(piece)) into.Add(piece);
        }
    }

    private static List<string> NamesOf(HashSet<Vehicle> list)
    {
        lock (list) return list.Where(v => !v.IsDisposed && !v.IsDebris).Select(v => v.Id).ToList();
    }

    private void ClearDebris(double gameNow, long now)
    {
        if (!ClearOldDebris)
        {
            if (_debrisSince.Count > 0) _debrisSince.Clear();   // switched on again, the time starts from zero
            return;
        }
        if (now - _lastDebrisLook < DebrisLookMs || Universe.CurrentSystem is not { } system) return;
        _lastDebrisLook = now;

        // the game's own choice of what is debris: never kittens, crewed or controllable craft, or the one being flown. Not asked
        // with PartFailure.CollectSystemDebris: that finds nothing while "Override Is Controllable" is on
        _debris.Clear();
        foreach (var a in system.All.UnsafeAsList()) if (a is Vehicle { IsDebris: true } scrap and not KittenEva && IsAbandoned(scrap)) _debris.Add(scrap);
        CollectPieces(_wreckage, IsAbandoned, _debris);
        CollectPieces(_dropped, IsJunk, _debris);

        _debrisNow.Clear();
        foreach (var piece in _debris) _debrisNow.Add(piece.Id);
        _stale.Clear();
        foreach (var id in _debrisSince.Keys) if (!_debrisNow.Contains(id)) _stale.Add(id);
        foreach (var id in _stale) _debrisSince.Remove(id);
        if (_debris.Count == 0) return;

        _followed.Clear();
        foreach (var view in ViewportRegistry.GameViews)
        {
            if (view.BaseCamera?.Following is Vehicle a) _followed.Add(a);
            if (view.MapCamera?.Following is Vehicle b) _followed.Add(b);
        }

        int cleared = 0, waiting = 0, docking = 0, engines = 0, watched = 0;
        var oldest = 0.0;
        foreach (var piece in _debris)
        {
            if (piece.IsDisposed) continue;
            if (!_debrisSince.TryGetValue(piece.Id, out var since) || since > gameNow) _debrisSince[piece.Id] = since = gameNow;
            oldest = Math.Max(oldest, gameNow - since);
            if (gameNow - since < DebrisMinutes * 60 || cleared >= MaxClearedAtOnce) { waiting++; continue; }
            if (piece.Parts.DockingPorts.Count > 0) { docking++; continue; }   // something can still dock with it
            if (HasPropulsion(piece)) { engines++; continue; }                 // a stage or a craft someone may still want
            if (_followed.Contains(piece)) { watched++; continue; }
            // the queue Clear Debris uses too: the game empties it when it is safe to take a vehicle away
            InputEvents.VehicleDestroyBuffer.Add(new InputEvents.VehicleDestroyData { Vehicle = piece });
            cleared++;
        }
        var found = _debris.Count;
        _debris.Clear();   // hold on to no vehicle that is gone
        _followed.Clear();
        if (cleared > 0) Log($"cleared {cleared} piece(s) of old debris");
        else if (now - _lastDebrisNote >= DebrisNoteMs)
        {
            _lastDebrisNote = now;
            Log($"debris: {found} piece(s), {waiting} waiting (the oldest {oldest:F0} of {DebrisMinutes * 60:F0} s), {docking} with a docking port, {engines} with an engine or thrusters, {watched} followed by a camera");
        }
    }
}
