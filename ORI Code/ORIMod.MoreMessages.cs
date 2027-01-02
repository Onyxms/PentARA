namespace PentARA;

// Puts the messages of all versions together. The first ones are in ORIMod.Exposure.cs, ORIMod.MixedDeaths.cs and ORIMod.Smell.cs; since v0.5
// every version has a file of its own, with a batch about what is new in it and a batch of general ones. To add a version: write
// ORIMod.Messages<nn>.cs and name its two batches in Batches().
public partial class Mod
{
    // Every list is optional. Any: poison, whatever it came from.
    private sealed class MessageBatch
    {
        public string[] Any = Array.Empty<string>(), Exhaust = Array.Empty<string>(), Cloud = Array.Empty<string>(),
            Leak = Array.Empty<string>(), Ground = Array.Empty<string>(), Fire = Array.Empty<string>(), Blast = Array.Empty<string>();
        public string[] FuelSmells = Array.Empty<string>(), LeakSmells = Array.Empty<string>(), ExhaustSmells = Array.Empty<string>(),
            GroundSmells = Array.Empty<string>();
    }

    private static MessageBatch[] Batches() => new[] { Version05, General05 };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string[]> _allLines = new();   // put together the first time they are needed

    private static string[] Lines(string name, Func<MessageBatch, string[]> list, params string[][] first) =>
        _allLines.GetOrAdd(name, _ => first.SelectMany(l => l).Concat(Batches().SelectMany(list)).Distinct().ToArray());

    private static string[] AnyLines() => Lines("any", b => b.Any, AnyDeath, AnyMixed);

    // Jokes that fit what did it
    private static string[] DeathLines(DeathCause cause) => cause switch
    {
        DeathCause.Exhaust => Lines("exhaust", b => b.Exhaust, ExhaustDeath, ExhaustMixed),
        DeathCause.Leak => Lines("leak", b => b.Leak),
        DeathCause.Ground => Lines("ground", b => b.Ground, GroundDeath, GroundMixed),
        DeathCause.Fire => Lines("fire", b => b.Fire, FireDeath, FireMixed),
        DeathCause.Blast => Lines("blast", b => b.Blast, BlastDeath),
        _ => Lines("cloud", b => b.Cloud, CloudDeath, CloudMixed),
    };

    private static string[] SmellLines(DeathCause? cause) => cause switch
    {
        DeathCause.Exhaust => Lines("exhaust smells", b => b.ExhaustSmells, ExhaustSmells),
        DeathCause.Ground => Lines("ground smells", b => b.GroundSmells, GroundSmells),
        DeathCause.Leak => Lines("leak smells", b => b.LeakSmells),
        _ => Lines("fuel smells", b => b.FuelSmells, FuelSmells),
    };

    // One that was not told lately. The choices in it are still open, as the same joke with other words is still the same joke.
    private static string Fresh(string[] lines, Queue<string> told, int remember)
    {
        lock (told)
        {
            var fresh = lines.Where(l => !told.Contains(l)).ToArray();
            var line = fresh.Length > 0 ? fresh[Random.Shared.Next(fresh.Length)] : lines[Random.Shared.Next(lines.Length)];
            told.Enqueue(line);
            while (told.Count > remember) told.Dequeue();
            return line;
        }
    }
}
