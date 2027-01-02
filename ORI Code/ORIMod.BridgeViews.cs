using System.Reflection;
using Brutal.Numerics;
using HarmonyLib;
using KSA;

namespace PentARA;

// Test bridge, part two: close-ups of an engine, and swinging its gimbal. Both only change anything once their command is used.
public partial class Mod
{
    private static (Vehicle Vehicle, int Nozzle, double Metres, double Back)? _closeUp;
    private static bool _closeUpHooked;
    private static (Celestial Planet, double3 Place, double3 Forward, double3 Up)? _stay;   // a camera that stays where it is, turning with the planet
    private static float2? _gimbalTest;   // degrees, for every gimbal
    private static bool _gimbalHooked;

    // "attitude": the autopilot holds a direction. pitch 90 is straight up, 0 level, heading 90 east; {"off":true} lets go.
    // Every physics step writes its own copy of the autopilot back over the craft's, so the target is set again after each one.
    private static (Vehicle Vehicle, double3 Target)? _hold;
    private static bool _holdHooked;

    private static BridgeReply Attitude(BridgeRequest command)
    {
        var v = Controlled();
        if (v == null) return Failed("no craft is being flown");
        if (command.Flag("off", false)) { _hold = null; v.FlightComputer.AttitudeMode = FlightComputerAttitudeMode.Manual; return Done(); }
        if (!_holdHooked)
        {
            Patch(new Harmony("pentara.attitude"), typeof(Vehicle), "UpdateFromTaskResultsUnsynchronized", null, nameof(HoldPostfix), "attitude test");
            _holdHooked = true;
        }
        double Radians(string name, double normal) => command.Number(name, normal) * Math.PI / 180;
        _hold = (v, new double3(Radians("roll", 0), Radians("pitch", 90), Math.IEEERemainder(Radians("heading", 90) - Math.PI / 2, 2 * Math.PI)));
        return Done();
    }

    private static void HoldPostfix(Vehicle __instance)
    {
        if (_hold is not { } h || !ReferenceEquals(h.Vehicle, __instance)) return;
        var computer = __instance.FlightComputer;
        computer.AttitudeFrame = VehicleReferenceFrame.EnuBody;
        computer.CustomAttitudeTarget = h.Target;
        computer.TrackTarget(FlightComputerAttitudeTrackTarget.Custom);
    }

    // "lookat": the camera goes round a pentaborane engine instead of the middle of the craft.
    //   metres = how far away, back = how far from the nozzle exit towards the tank to look, off = back to normal
    private static BridgeReply LookAt(BridgeRequest command)
    {
        if (command.Flag("off", false)) { _closeUp = null; _stay = null; return Done(); }
        var v = Controlled();
        if (v == null) return Failed("no craft is being flown");
        if (!_closeUpHooked)
        {
            Patch(new Harmony("pentara.closeup"), typeof(OrbitController), "OnFrame", null, nameof(CloseUpPostfix), "close-up camera");
            _closeUpHooked = true;
        }
        if (command.Flag("stay", false))
        {
            if (v.Parent is not Celestial planet) return Failed($"{v.Id} is not near a planet or moon");
            var camera = Program.GetMainCamera();
            var still = planet.GetCcf2Cce().Inverse();
            _closeUp = null;
            _stay = (planet, (camera.PositionEcl - planet.GetPositionEcl()).Transform(still), camera.GetForwardEcl().Transform(still), camera.GetUpEcl().Transform(still));
            return Done();
        }
        var nozzles = new List<ToxicNozzle>();
        PentaboraneNozzles(v, false, nozzles);
        PentaboraneNozzles(v, true, nozzles);
        var index = (int)command.Number("nozzle", 0);
        if (index < 0 || index >= nozzles.Count) return Failed($"{v.Id} has {nozzles.Count} pentaborane nozzle(s)");
        _closeUp = (v, index, command.Number("metres", 3), command.Number("back", 0.55));
        return Done(new() { ["nozzles"] = nozzles.Count });
    }

    private static readonly List<ToxicNozzle> _closeUpNozzles = new();

    private static void CloseUpPostfix(OrbitController __instance)
    {
        if (_stay is { } s)
        {
            var turn = s.Planet.GetCcf2Cce();
            var at = s.Planet.GetPositionEcl() + s.Place.Transform(turn);
            __instance.Camera.LookAt(at, at + s.Forward.Transform(turn) * 100, s.Up.Transform(turn));
            return;
        }
        if (_closeUp is not { } c || c.Vehicle.IsDisposed) return;
        try
        {
            _closeUpNozzles.Clear();
            PentaboraneNozzles(c.Vehicle, false, _closeUpNozzles);
            PentaboraneNozzles(c.Vehicle, true, _closeUpNozzles);
            if (c.Nozzle >= _closeUpNozzles.Count) return;
            var n = _closeUpNozzles[c.Nozzle];
            var camera = __instance.Camera;
            camera.PositionEcl = n.Position - n.Exhaust * c.Back - camera.GetForwardEcl() * c.Metres;
        }
        catch (Exception e) { _closeUp = null; Log($"close-up camera error: {Inner(e).Message}"); }
    }

    // "gimbal": the angle of every gimbal on the craft; y and z (degrees) hold them there for a look, off lets the game steer again
    private static BridgeReply Gimbals(BridgeRequest command)
    {
        if (command.Flag("off", false)) _gimbalTest = null;
        var y = command.Number("y", double.NaN);
        var z = command.Number("z", double.NaN);
        if (!double.IsNaN(y) || !double.IsNaN(z))
        {
            if (!_gimbalHooked)
            {
                Patch(new Harmony("pentara.gimbal"), typeof(Gimbal), "GetCommand", null, nameof(GimbalPostfix), "gimbal test");
                _gimbalHooked = true;
            }
            _gimbalTest = new float2(float.IsFinite((float)y) ? (float)y : 0, float.IsFinite((float)z) ? (float)z : 0);
        }

        var v = Controlled();
        if (v == null) return Failed("no craft is being flown");
        var list = new List<object?>();
        foreach (var g in v.Parts.Gimbals.ModulesAndAllStates)
            list.Add(new Dictionary<string, object?>
            {
                ["part"] = g.Module.Parent?.FullPart?.DisplayName,
                ["y_deg"] = Round(g.State.AngleY * 180 / Math.PI), ["z_deg"] = Round(g.State.AngleZ * 180 / Math.PI),
                ["max_y_deg"] = Round(g.Module.AxisY.MaxAngle * 180 / Math.PI), ["max_z_deg"] = Round(g.Module.AxisZ.MaxAngle * 180 / Math.PI),
            });
        return Done(new() { ["held"] = _gimbalTest != null, ["gimbals"] = list });
    }

    // "engine": what the game works out for every engine on the craft: thrust and specific impulse, in vacuum and at sea level
    private static BridgeReply EngineNumbers(BridgeRequest command)
    {
        var v = Controlled();
        if (v == null) return Failed("no craft is being flown");
        var list = new List<object?>();
        foreach (var e in v.Parts.Modules.Get<EngineController>())
            foreach (var r in e.Rockets)
            {
                var d = new Dictionary<string, object?> { ["part"] = e.Parent?.FullPart?.DisplayName, ["cycle"] = r.Cycle.ToString() };
                double vacuumThrust = 0, vacuumFlow = 0, seaThrust = 0, seaFlow = 0;
                foreach (var n in r.AllNozzles)
                {
                    var conditions = n.Core.DesignConditions;
                    var vac = n.ComputePerformance(in conditions, 0f);
                    var sea = n.ComputePerformance(in conditions, 101325f);
                    d[n.GetType().Name] = new Dictionary<string, object?>
                    {
                        ["vacuum_kn"] = Round(vac.GetTotalThrust() / 1000.0, 1), ["vacuum_isp_s"] = Round(vac.GetTotalThrust() / vac.MassFlowRate / 9.80665, 1),
                        ["sea_kn"] = Round(sea.GetTotalThrust() / 1000.0, 1), ["sea_isp_s"] = Round(sea.GetTotalThrust() / sea.MassFlowRate / 9.80665, 1),
                        ["flow_kg_s"] = Round(vac.MassFlowRate, 1),
                    };
                    vacuumThrust += vac.GetTotalThrust(); vacuumFlow += vac.MassFlowRate; seaThrust += sea.GetTotalThrust(); seaFlow += sea.MassFlowRate;
                }
                d["all_nozzles_vacuum_isp_s"] = Round(vacuumThrust / vacuumFlow / 9.80665, 1);
                d["all_nozzles_sea_isp_s"] = Round(seaThrust / seaFlow / 9.80665, 1);
                list.Add(d);
            }
        return Done(new() { ["engines"] = list });
    }

    // "key": hold or let go of one of the game's own control keys on the flown craft, by its name in the game
    private static BridgeReply Key(BridgeRequest command)
    {
        var v = Controlled();
        if (v == null) return Failed("no craft is being flown");
        try { KsaReflect.Press(v, command.String("action"), command.Flag("down", true)); }
        catch (Exception e) { return Failed(Inner(e).Message); }
        return Done();
    }

    private static void GimbalPostfix(Gimbal __instance, ref float2 __result)
    {
        if (_gimbalTest is not { } t) return;
        static float Held(float degrees, float max) => Math.Clamp(degrees * MathF.PI / 180, -max, max);
        __result = new float2(Held(t.X, __instance.AxisY.MaxAngle), Held(t.Y, __instance.AxisZ.MaxAngle));
    }
}
