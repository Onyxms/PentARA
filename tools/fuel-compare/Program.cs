// Compares pentaborane with the game's own fuels, from the same data files the game uses. Nothing has to run.
//
//   dotnet run -- <PentARA folder> <Kitten Space Agency folder> [chamber pressure in bar, default 120] [area ratio, default 16]
//
// Every fuel gets the same ideal engine (same pressure, same nozzle, no losses), so the numbers are a little higher than
// real engines reach in the game; what matters is how the fuels compare.
using System.Xml.Linq;

if (args.Length < 2) { Console.WriteLine("usage: fuel-compare <PentARA folder> <Kitten Space Agency folder> [bar] [area ratio]"); return 1; }
var core = Path.Combine(args[1], "Content", "Core");
var bar = args.Length > 2 ? double.Parse(args[2]) : 120;
var areaRatio = args.Length > 3 ? double.Parse(args[3]) : 16;
const double G0 = 9.80665, Gas = 8.314462618;

// the stage: one aluminium tank with 4 mm walls (the 3 m wide, 6 m long stock tank), and an engine of the Verdure's weight
const double TankM3 = Math.PI * 1.5 * 1.5 * 6, TankKg = (2 * Math.PI * 1.5 * 6 + 2 * Math.PI * 1.5 * 1.5) * 0.004 * 2800, EngineKg = 1470, SameMassKg = 30000;

var reactions = new[] { Path.Combine(core, "Reactions.xml"), Path.Combine(args[0], "OnyxRandomIshReactions.xml") }
    .SelectMany(f => XDocument.Load(f).Root!.Elements("MixtureReaction")).ToList();
var density = new[] { Path.Combine(core, "Volatiles.xml"), Path.Combine(args[0], "OnyxRandomIshVolatiles.xml") }
    .SelectMany(f => XDocument.Load(f).Root!.Elements("Substance"))
    .Where(s => s.Element("Liquid")?.Element("StorageDensity") != null)
    .ToDictionary(s => (string)s.Attribute("Id")!, s => (double)s.Element("Liquid")!.Element("StorageDensity")!.Attribute("KgPerM3")!);

var rows = new List<Row>();
foreach (var r in reactions)
{
    var parts = r.Element("Reactants")!.Elements("Reactant").Select(x => (string)x.Attribute("Ref")!).ToArray();
    if (parts.Length != 2 || !parts.All(density.ContainsKey)) continue;
    var table = r.Element("MixtureRatioConditions")!.Elements("MixtureRatioCondition").Select(m => (
        Ratio: (double)m.Attribute("Value")!,
        At: m.Element("PressureConditions")!.Elements("PressureCondition").Select(p => new[]
        {
            (double)p.Element("LnPressure")!.Attribute("Value")!, (double)p.Element("Temperature")!.Attribute("K")!,
            (double)p.Element("Gamma")!.Attribute("Value")!, (double)p.Element("MolarMass")!.Attribute("GPerMol")!,
        }).OrderBy(p => p[0]).ToList())).OrderBy(m => m.Ratio).ToList();
    var ratio = (double)r.Element("DefaultMixtureRatio")!;

    var ln = Math.Log(bar * 1e5);
    var perRatio = table.Select(m => (m.Ratio, Values: Between(m.At, p => p[0], p => p, ln))).ToList();
    double IspAt(double x) { var v = Between(perRatio, m => m.Ratio, m => m.Values, x); return VacuumIsp(v[1], v[2], v[3] / 1000); }

    // ratio = kg of oxidiser for each kg of fuel; the first reactant is the fuel
    var mixed = (1 + ratio) / (1 / density[parts[0]] + ratio / density[parts[1]]);
    // looked for from 1 upwards: below that the pentaborane table counts only the gas and leaves out the solid boron, which flatters it
    var best = Enumerable.Range(0, 500).Select(i => 1 + i * 0.02).MaxBy(IspAt);
    rows.Add(new Row((string)r.Attribute("Id")!, ratio, best, IspAt(ratio), mixed));
}

Console.WriteLine($"Same engine for all: {bar:F0} bar, area ratio {areaRatio:F0}, no losses.\n");
Console.WriteLine("| Fuel | Mixture ratio | Best ratio | Vacuum impulse (s) | Density (kg/m3) |\n| --- | --- | --- | --- | --- |");
foreach (var r in rows.OrderByDescending(r => r.Isp)) Console.WriteLine($"| {r.Id} | {r.Ratio:0.##} | {r.Best:0.##} | {r.Isp:F0} | {r.Density:F0} |");
foreach (var payload in new[] { 2000.0, 10000, 40000 })
{
    Console.WriteLine($"\nDelta-v in m/s with {payload / 1000:F0} t on top:\n\n| Fuel | Same tank ({TankM3:F0} m3) | Same fuel mass ({SameMassKg / 1000:F0} t) |\n| --- | --- | --- |");
    foreach (var r in rows.OrderByDescending(r => SameSize(r, payload))) Console.WriteLine($"| {r.Id} | {SameSize(r, payload):F0} | {SameMass(r, payload):F0} |");
}
return 0;

double SameSize(Row r, double payload) { var dry = payload + EngineKg + TankKg; return r.Isp * G0 * Math.Log((dry + TankM3 * r.Density) / dry); }
double SameMass(Row r, double payload) { var dry = payload + EngineKg + TankKg * (SameMassKg / r.Density / TankM3); return r.Isp * G0 * Math.Log((dry + SameMassKg) / dry); }

// straight-line interpolation in a sorted table, held at the ends
static double[] Between<T>(List<T> table, Func<T, double> key, Func<T, double[]> values, double at)
{
    if (at <= key(table[0])) return values(table[0]);
    for (var i = 1; i < table.Count; i++)
    {
        if (at > key(table[i])) continue;
        var t = (at - key(table[i - 1])) / (key(table[i]) - key(table[i - 1]));
        return values(table[i - 1]).Zip(values(table[i]), (a, b) => a + (b - a) * t).ToArray();
    }
    return values(table[^1]);
}

double VacuumIsp(double temperature, double gamma, double kgPerMol)
{
    double Area(double mach) => 1 / mach * Math.Pow(2 / (gamma + 1) * (1 + (gamma - 1) / 2 * mach * mach), (gamma + 1) / (2 * (gamma - 1)));
    double low = 1, high = 30;
    for (var i = 0; i < 80; i++) { var mid = (low + high) / 2; if (Area(mid) < areaRatio) low = mid; else high = mid; }
    var pressure = Math.Pow(1 + (gamma - 1) / 2 * low * low, -gamma / (gamma - 1));   // at the exit, as a share of the chamber
    var r = Gas / kgPerMol;
    var speed = Math.Sqrt(2 * gamma / (gamma - 1) * r * temperature * (1 - Math.Pow(pressure, (gamma - 1) / gamma)));
    var characteristic = Math.Sqrt(r * temperature / gamma) * Math.Pow((gamma + 1) / 2, (gamma + 1) / (2 * (gamma - 1)));
    return (speed + pressure * areaRatio * characteristic) / G0;
}

sealed record Row(string Id, double Ratio, double Best, double Isp, double Density);
