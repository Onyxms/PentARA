using System.Reflection.Emit;
using HarmonyLib;
using KSA;

namespace PentARA;

// Green sparks. When an engine starts or stops, the game throws out a handful of gold sparks from the nozzle
// (Vehicle.SpawnThrusterSparks, the emitter "ThrusterSparks"). Burning boron glows green, so a nozzle that burns a boron fuel
// gets green ones instead. It goes by the fuel, not by the part, so every pentaborane or diborane engine gets them, also new ones.
public partial class Mod
{
    private const string GreenSparks = "PentARA_ThrusterSparksGreen";   // in OnyxRandomIshExplosions.xml

    private static void InstallSparksPatch(Harmony harmony)
    {
        try
        {
            var original = AccessTools.Method(typeof(Vehicle), "SpawnThrusterSparks");
            if (original == null) { Log("green sparks: the game's method was not found, sparks stay gold"); return; }
            harmony.Patch(original, transpiler: new HarmonyMethod(AccessTools.Method(typeof(Mod), nameof(SparksTranspiler))));
        }
        catch (Exception e) { Log($"green sparks patch failed, sparks stay gold: {e.Message}"); }
    }

    // Swaps the game's fixed name "ThrusterSparks" for a choice made per nozzle. If the game changes, nothing is swapped.
    private static IEnumerable<CodeInstruction> SparksTranspiler(IEnumerable<CodeInstruction> code)
    {
        foreach (var c in code)
        {
            if (c.opcode == OpCodes.Ldstr && c.operand as string == "ThrusterSparks")
            {
                yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(c);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Mod), nameof(SparksFor)));
            }
            else yield return c;
        }
    }

    private static string SparksFor(ModuleStateful<RocketNozzle, RocketNozzleState, EmptyStruct, RocketNozzleFxState>.StateList.ModuleAndAllStatesRef nozzle)
    {
        try { return IsPentaboraneReaction(nozzle.Module.Core?.Reaction) ? GreenSparks : "ThrusterSparks"; }
        catch { return "ThrusterSparks"; }
    }
}
