using HarmonyLib;
using KSA;

namespace PentARA;

// Electricity for pentaborane engines: valves, gimbal and igniter run on battery power.
//
// Every engine gets the same kind of consumer the game gives to antennas: a relay, which only draws while something switches
// it on. The game does the rest itself: it finds the batteries the engine is wired to, drains them, and counts the engine in
// its own forecast of how long they last. Here the relay is only switched on and off with the engine, and an engine without
// power is shut down.
public partial class Mod
{
    private static bool ElectricityEnabled = false;
    private static double EngineWatts = 100;           // while running, for an engine the size of the Verdure
    private static double IgniterWatts = 500;          // on top of that, for the first moment
    private const double IgniterSeconds = 1;
    private const string EngineRelayKey = "PentARA_EnginePower";
    private const double VerdureThroat = 0.4355;       // m2 of nozzle throat, turbine exhaust included: the engine the watts are for

    private sealed class EnginePower
    {
        public EngineController Engine = null!;
        public PowerConsumer Relay = null!;
        public double Size = 1;         // compared with the Verdure
        public bool NeedsIgniter;
        public bool Running;
        public double Started;          // game time
    }

    private static readonly Dictionary<Vehicle, List<EnginePower>> _power = new();
    private static readonly Dictionary<Vehicle, long> _powerRead = new();
    private static readonly Dictionary<string, long> _powerTold = new();

    private static void InstallPowerPatch(Harmony harmony)
    {
        Patch(harmony, typeof(EngineController), "CreateComponents", null, nameof(EngineCreatedPostfix), "engine power patch");
    }

    // The engine's part is being put together: give it a relay, switched off. It costs nothing until the option is on.
    private static void EngineCreatedPostfix(Part __0, PartTemplate __1)
    {
        try
        {
            if (__1?.Id?.StartsWith("PentARA_", StringComparison.Ordinal) != true || __0.Modules.Get<EngineController>().Length == 0) return;
            PowerConsumer.AddRelay(__0, EngineRelayKey, new Watts((float)EngineWatts));
        }
        catch (Exception e) { Log($"engine power error: {e.Message}"); }
    }

    private static List<EnginePower> EnginesWithPower(Vehicle v, long now)
    {
        if (_power.TryGetValue(v, out var list) && now - _powerRead[v] < PentaRecheckMs) return list;
        var old = list;
        list = new();
        foreach (var engine in v.Parts.Modules.Get<EngineController>())
        {
            if (!BurnsPentaborane(engine)) continue;
            PowerConsumer? relay = null;
            foreach (var c in engine.Parent.Modules.Get<PowerConsumer>()) if (c.TemplateId == EngineRelayKey) relay = c;
            if (relay == null) continue;
            if (old?.Find(e => ReferenceEquals(e.Engine, engine)) is { } known) { list.Add(known); continue; }
            var entry = new EnginePower { Engine = engine, Relay = relay };
            var throat = 0.0;
            foreach (var m in v.Parts.RocketNozzles.ModulesAndAllStates)
                if (m.Module is var nozzle && Array.IndexOf(engine.Rockets, nozzle.Rocket) >= 0)
                {
                    throat += nozzle.ThroatArea;
                    // pentaborane lights itself with nitrogen tetroxide and fluorine; oxygen and peroxide need a spark
                    if (nozzle.Core?.Reaction is { } r && !LightsItself(r)) entry.NeedsIgniter = true;
                }
            if (throat > 0) entry.Size = Math.Clamp(throat / VerdureThroat, 0.05, 20);
            list.Add(entry);
        }
        _power[v] = list;
        _powerRead[v] = now;
        return list;
    }

    private static bool LightsItself(Reaction r) =>
        r.ReactantPhases is { } phases && phases.Any(p => p?.Id is { } id && (id.StartsWith("N2O4(", StringComparison.Ordinal) || id.StartsWith("F2(", StringComparison.Ordinal)));

    private static readonly HashSet<Rocket> _firingRockets = new();

    private void UpdatePower(double gameNow, long now)
    {
        if (!ElectricityEnabled)
        {
            if (_power.Count == 0) return;
            foreach (var engines in _power.Values) foreach (var e in engines) e.Relay.IsRelaying = false;
            ForgetPower();
            return;
        }
        foreach (var v in _vehicles)
        {
            if (v.IsDisposed || !_pentaVehicles.Contains(v.Id)) continue;
            var engines = EnginesWithPower(v, now);
            if (engines.Count == 0) continue;
            _firingRockets.Clear();
            foreach (var m in v.Parts.RocketNozzles.ModulesAndAllStates) if (m.State.ThrustFraction > 0) _firingRockets.Add(m.Module.Rocket);

            var shut = 0;
            foreach (var e in engines)
            {
                var fires = Array.Exists(e.Engine.Rockets, _firingRockets.Contains);
                if (fires && !e.Running) e.Started = gameNow;
                e.Running = fires;
                var lighting = fires && e.NeedsIgniter && gameNow - e.Started < IgniterSeconds;
                e.Relay.Consumed = new Watts((float)((EngineWatts + (lighting ? IgniterWatts : 0)) * e.Size));
                e.Relay.IsRelaying = fires;
                if (!fires || e.Relay.PowerManager.ResourceAvailable(v.Parts.Batteries.States) || DebugControllable()) continue;   // still drawn while the override is on, just never shut down
                e.Engine.SetIsActive(v, false);   // no power to hold the valves open
                e.Relay.IsRelaying = false;
                shut++;
            }
            if (shut == 0 || (_powerTold.TryGetValue(v.Id, out var told) && now - told < 5000)) continue;
            _powerTold[v.Id] = now;
            Log($"{v.Id}: {shut} engine(s) shut down, no electricity");
            TimedAlert.CreateWarning($"{v.Id}: engines shut down, NO ELECTRICITY", 6);
        }
        if (_power.Count > _vehicles.Count)
            foreach (var gone in _power.Keys.Where(k => k.IsDisposed || !_vehicles.Contains(k)).ToList()) { _power.Remove(gone); _powerRead.Remove(gone); }
    }

    // "Override Is Controllable" in the game's physics debug window: a vehicle that may be flown whatever state it is in,
    // so its engines keep running without power too
    private static readonly System.Reflection.FieldInfo? _overrideControllable = AccessTools.Field(typeof(Vehicle), "_overrideIsControllable");
    private static bool DebugControllable() => _overrideControllable?.GetValue(null) is true;

    private static void ForgetPower()
    {
        _power.Clear();
        _powerRead.Clear();
        _powerTold.Clear();
    }

    // For the test bridge: what the engines draw and how long the batteries last, by the game's own count
    private static List<object?> PowerOf(Vehicle v)
    {
        var list = new List<object?>();
        foreach (var e in EnginesWithPower(v, Environment.TickCount64))
        {
            var forecast = PowerForecast.Compute(v.Parts, e.Relay.Parent);
            list.Add(new Dictionary<string, object?>
            {
                ["engine"] = e.Relay.Parent.FullPart.Id, ["running"] = e.Running, ["size"] = Round(e.Size), ["igniter"] = e.NeedsIgniter,
                ["watts"] = Round(e.Relay.Consumed.Value()), ["drain"] = forecast.Drain.ToString(), ["battery_j"] = Round(forecast.Charge.Value()),
                ["all_draw_w"] = Round(forecast.Draw.Value()), ["supply_w"] = Round(forecast.Supply.Value()),
            });
        }
        return list;
    }
}
