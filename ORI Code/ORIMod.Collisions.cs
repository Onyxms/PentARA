using System.Collections.Concurrent;
using System.Numerics;
using BepuPhysics;
using BepuPhysics.Collidables;
using BepuPhysics.CollisionDetection;
using BepuUtilities;
using Brutal.Numerics;
using HarmonyLib;
using KSA;

namespace PentARA;

// Two craft that hit each other, or a piece of debris that hits a craft: does a tank crack?
//
// The game itself only knows whole and broken. It spreads a hit over the whole side of a part and takes the weight of the craft off it, so a
// light piece does nothing at all to a heavy rocket, and two heavy rockets go from nothing to broken at once. For a leak it is the energy of
// the hit that counts, as for the real thing. Speed and energy are those at the place where they touch: a spinning craft hits harder with its
// nose than its middle does, and a hit far from the middle turns the craft away instead of denting it:
//  - below 1 m/s or 5 kJ: a bump, nothing happens. Docking is done at 0.1 to 0.3 m/s
//  - from 5 to 100 kJ: the tank holds but may crack, the harder the likelier (KnockChance in ORIMod.Leaks.cs). 5 kJ is an empty tank of
//    1.4 tonnes at 2.7 m/s, or 50 kg at 14 m/s. A 7-tonne cargo ship at 3 m/s would be 31 kJ
//  - the same between a craft and its own stage or ring, in the first 3 s after a separation on purpose: nothing, they often touch
//  - harder than the part can take: it breaks. The game decides that, but it only measures the push at the moment itself, which differs from hit
//    to hit. So from 400 kJ on a pentaborane tank always breaks: 1.4 tonnes at 24 m/s, or two big rockets at 3 m/s
public partial class Mod
{
    private const double BumpSpeed = 1, FullSpeed = 3;                      // m/s: heavy craft have a lot of energy even when they only bump, so the speed counts too
    private const double CrackEnergy = 5_000, HoleEnergy = 100_000, BreakEnergy = 400_000;         // J

    private readonly record struct Touch(BodyHandle Body, BodyHandle Other, int SubShape, Vector3 Normal, Vector3 Point);

    // The game works on several groups of craft at the same time, each with its own PartContactLoad. It starts to brake two craft just before they
    // touch, so the speed of the step in which they do is too low, by chance: that is why the speeds of the last few steps are kept
    private sealed class Meeting
    {
        public readonly ConcurrentQueue<Touch> Touches = new();
        public readonly Dictionary<int, (Vector3 Speed, Vector3 Spin)>[] Before = { new(), new(), new(), new() };
        public int Step;
    }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PartContactLoad, Meeting> _meetings = new();
    private static AccessTools.FieldRef<PartContactLoad, Dictionary<int, Vector3>>? _speedsBefore, _spinsBefore;

    private static void InstallCollisions(Harmony harmony)
    {
        try
        {
            _speedsBefore = AccessTools.FieldRefAccess<PartContactLoad, Dictionary<int, Vector3>>("_velocityBeforeStep");
            _spinsBefore = AccessTools.FieldRefAccess<PartContactLoad, Dictionary<int, Vector3>>("_angularBeforeStep");
            Patch(harmony, typeof(PartContactLoad), "Report", null, nameof(TouchPostfix), "collisions");
            Patch(harmony, typeof(PartContactLoad), "Apply", nameof(CollisionPrefix), null, "collision energy");
            Patch(harmony, typeof(PartContactLoad), "Forget", null, nameof(ForgetPostfix), "collision end");
        }
        catch (Exception e) { Log($"collisions failed: {e.Message}"); }
    }

    // Every place where something touches something, several threads at once: only note the ones between two craft
    private static void TouchPostfix(PartContactLoad __instance, CollidablePair pair, BodyHandle body, int subShapeIdx, float summedDepth, Vector3 normalPhys, Vector3 pointBody)
    {
        if (!SlowLeaksEnabled || subShapeIdx < 0 || !(summedDepth > 0)) return;
        if (pair.A.Mobility == CollidableMobility.Static || pair.B.Mobility == CollidableMobility.Static) return;       // the ground
        var other = pair.A.BodyHandle.Value == body.Value ? pair.B.BodyHandle : pair.A.BodyHandle;
        _meetings.GetOrCreateValue(__instance).Touches.Enqueue(new Touch(body, other, subShapeIdx, normalPhys, pointBody));
    }

    // Another craft can get the same number later
    private static void ForgetPostfix(PartContactLoad __instance, BodyHandle body)
    {
        if (_meetings.TryGetValue(__instance, out var meeting)) foreach (var step in meeting.Before) step.Remove(body.Value);
    }

    private static bool HoldsPentaborane(Part part)
    {
        foreach (var tank in part.Modules.Get<Tank>()) foreach (var mole in tank.Moles) if (IsPentaborane(mole)) return true;
        return false;
    }

    // How easily a push at this place moves that place: 1/mass in the middle of a craft, more towards its ends
    private static double Give(BodyReference body, Vector3 arm, Vector3 way)
    {
        body.ComputeInverseInertia(out var inertia);
        var turn = Vector3.Cross(arm, way);
        Symmetric3x3.TransformWithoutOverlap(turn, inertia, out var spin);
        return body.LocalInertia.InverseMass + Math.Max(Vector3.Dot(turn, spin), 0);
    }

    // After the step, with the speeds from before it still at hand
    private static void CollisionPrefix(PartContactLoad __instance, ConstraintSim sim)
    {
        if (!SlowLeaksEnabled || sim.HandleToState.Count < 2) return;
        var meeting = _meetings.GetOrCreateValue(__instance);
        try
        {
            var spins = _spinsBefore!(__instance);
            var step = meeting.Before[meeting.Step = (meeting.Step + 1) % meeting.Before.Length];
            step.Clear();
            foreach (var (body, speed) in _speedsBefore!(__instance)) step[body] = (speed, spins.TryGetValue(body, out var spin) ? spin : default);
            while (meeting.Touches.TryDequeue(out var t))
            {
                var bodyA = sim.Simulation.Bodies[t.Body];
                var bodyB = sim.Simulation.Bodies[t.Other];
                var armA = Vector3.Transform(t.Point, bodyA.Pose.Orientation);          // from the middle of each craft to where they touch
                var armB = bodyA.Pose.Position + armA - bodyB.Pose.Position;
                var closing = 0f;
                foreach (var then in meeting.Before)
                    if (then.TryGetValue(t.Body.Value, out var a) && then.TryGetValue(t.Other.Value, out var b))
                        closing = Math.Max(closing, Math.Abs(Vector3.Dot(a.Speed + Vector3.Cross(a.Spin, armA) - b.Speed - Vector3.Cross(b.Spin, armB), t.Normal)));
                if (!(closing >= BumpSpeed)) continue;
                if (!sim.HandleToState.TryGetValue(t.Body, out var craft) || !sim.HandleToState.TryGetValue(t.Other, out var hitBy) || craft.IsKitten || hitBy.IsKitten) continue;
                var energy = 0.5 * closing * closing / Math.Max(Give(bodyA, armA, t.Normal) + Give(bodyB, armB, t.Normal), 1e-9);
                if (!(energy >= CrackEnergy)) continue;
                RememberHit(craft.ReadOnlyVehicle, closing);
                var handles = craft.BepuHandles;
                if (!handles.TryGetContactPartIndex(t.SubShape, out var i) || i >= handles.ContactParts.Length) continue;
                if (energy >= BreakEnergy && HoldsPentaborane(handles.ContactParts[i]))
                {
                    // as if the game had measured twice what it can take. The game then breaks it off itself, in the same step
                    var enough = handles.ContactParts[i].CrashTolerancePascals * PartStructuralLimits.ReferenceContactSeconds * 2;
                    if (handles.ContactAccumulators[i] < enough) handles.ContactAccumulators[i] = enough;
                    if (BridgeEnabled) Log($"too hard for {handles.ContactParts[i].Id}: hit by another craft at {closing:F1} m/s, {energy / 1000:F0} kJ");
                    continue;
                }
                if (JustParted(craft.ReadOnlyVehicle) && JustParted(hitBy.ReadOnlyVehicle)) { if (BridgeEnabled) Log($"no harm to {handles.ContactParts[i].Id}: touched at {closing:F1} m/s while parting, {energy / 1000:F0} kJ"); continue; }
                var share = KnockFrom + (1 - KnockFrom) * Math.Clamp(Math.Min(Math.Log(energy / CrackEnergy) / Math.Log(HoleEnergy / CrackEnergy), (closing - BumpSpeed) / (FullSpeed - BumpSpeed)), 0, 1);
                var centre = handles.CenterOfMassAsmb;
                NoteKnock(handles.ContactParts[i], share, closing, energy, new double3(centre.X + t.Point.X, centre.Y + t.Point.Y, centre.Z + t.Point.Z));
            }
        }
        catch (Exception e) { meeting.Touches.Clear(); if (_knockErrors++ == 0) Log($"collision patch error: {e}"); }
    }
}
