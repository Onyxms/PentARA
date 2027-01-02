using Brutal.Numerics;
using Emitter = KSA.Rendering.Particles.ParticleEmitter<KSA.Rendering.Particles.ParticleUpdateData, KSA.Rendering.Particles.ParticleRenderData>;

namespace PentARA;

// What every fuel looks like when it is dumped. Most of them have no colour: what you see is white, the frost and mist that the cold makes in air,
// and in space the ice that it freezes into at once and that shines in the sun.
//   nitrogen tetroxide   red-brown: it falls apart into nitrogen dioxide      https://en.wikipedia.org/wiki/Dinitrogen_tetroxide
//   fluorine             bright yellow as a liquid, very pale as a gas        https://en.wikipedia.org/wiki/Phases_of_fluorine
//   oxygen               a light sky blue as a liquid                         https://en.wikipedia.org/wiki/Liquid_oxygen
//   hydrogen             a cloud in air, that is the water in the air         https://h2tools.org/node/1131       In space there is next to nothing to see
//   pentaborane, diborane   have no colour in real life. The pale green is PentARA's own, the green of their flame
// A tank that holds more than one gets the colour in between, by weight.
public partial class Mod
{
    // Thick: how well it can be seen in space. Wide: how far it fans out
    internal sealed record DumpLook(float3 Colour, float Thick = 1, float Wide = 1);

    private static readonly DumpLook Clear = new(new float3(1, 1, 1));

    // The first one that fits. The game's names, and the ones other mods use for the same thing
    private static readonly (string Start, DumpLook Look)[] DumpLooks =
    {
        ("B5H9(", new(new float3(0.82f, 1.06f, 0.56f))),
        ("B2H6(", new(new float3(0.78f, 1.08f, 0.74f), 0.7f, 1.4f)),       // a gas as soon as it is out
        ("N2O4(", new(new float3(0.76f, 0.24f, 0.06f))), ("NO2(", new(new float3(0.76f, 0.24f, 0.06f))),
        ("F2(", new(new float3(1.08f, 1, 0.42f), 0.85f, 1.1f)),
        ("O2(", new(new float3(0.94f, 1, 1.08f))),
        ("H2(", new(new float3(0.98f, 1, 1.05f), 0.4f, 1.9f)), ("AntiH2(", new(new float3(0.98f, 1, 1.05f), 0.4f, 1.9f)),
        ("CH4(", new(new float3(0.97f, 1, 1.03f), 0.7f, 1.4f)),
        ("Kerosene(", new(new float3(1.05f, 1, 0.88f), 1, 0.7f)),          // an oil: drops, not gas
        ("He(", new(new float3(1, 1, 1), 0.25f, 2.2f)), ("Ar(", new(new float3(1, 1, 1), 0.25f, 2)), ("Kr(", new(new float3(1, 1, 1), 0.25f, 2)), ("Xe(", new(new float3(1, 1, 1), 0.25f, 2)), ("N2(", new(new float3(1, 1, 1), 0.3f, 2)),
    };

    internal static DumpLook DumpLookOf(string id)
    {
        foreach (var (start, look) in DumpLooks)
            if (id.StartsWith(start, StringComparison.Ordinal)) return look;
        return Clear;      // water, ammonia, hydrazine, MMH, peroxide, alcohol: white
    }

    // How much one of them counts in a mix. White drops in between make a strong colour paler quickly: red-brown with as much white is a light brown, not pink
    private static double Weight(DumpLook look, double kg) => look.Colour.Y < 0.5f ? kg / 3 : kg;

    private static DumpLook Blend(DumpLook a, double kgA, DumpLook b, double kgB)
    {
        var s = (float)(kgB / Math.Max(kgA + kgB, 1e-9));
        float Mix(float x, float y) => MathF.Pow(x, 1 - s) * MathF.Pow(y, s);
        return new(new float3(Mix(a.Colour.X, b.Colour.X), Mix(a.Colour.Y, b.Colour.Y), Mix(a.Colour.Z, b.Colour.Z)), a.Thick * (1 - s) + b.Thick * s, a.Wide * (1 - s) + b.Wide * s);
    }

    private static void Colour(Emitter e, DumpLook look, bool space)
    {
        float4 Tinted(float4 c) => new(c.X * look.Colour.X, c.Y * look.Colour.Y, c.Z * look.Colour.Z, c.W);
        e.ParticleInfo.Color = Tinted(e.ParticleInfo.Color);
        e.EnvelopeColorStart = Tinted(e.EnvelopeColorStart);
        e.EnvelopeColorMid = Tinted(e.EnvelopeColorMid);
        e.EnvelopeColorEnd = Tinted(e.EnvelopeColorEnd);
        if (!space) return;
        e.Opacity *= look.Thick;
        e.EmitterSpawnInfo.Extents.X *= look.Wide;
    }

    private static void Stream(Emitter e)
    {
        // The game lets go of a handful of particles at once, every frame. At this speed that is a row of puffs: spread along the way they fly in one frame they are one stream.
        double was = 0, step = 0;
        e.EmitterSpawnInfo.EmitterSpawnLogic = x =>
        {
            if (x.SimulationTimeElapsed != was) { step = Math.Clamp(x.SimulationTimeElapsed - was, 0, 0.1); was = x.SimulationTimeElapsed; }
            return float4x4.CreateTranslation(new float3(Random.Shared.NextSingle() * (float)step * x.ParticleInfo.Velocity.X, 0, 0));
        };
    }
}
