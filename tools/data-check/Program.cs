// Looks for mistakes in the mod's data files without starting the game. Run it before every release.
//
//   dotnet run -- <PentARA folder> [Kitten Space Agency folder, default the KSA_DIR variable]
//
// It checks that every file loads and is listed in mod.toml, every Ref points at something, every mesh is in its .glb, variants
// only differ in their SubParts, the names used in the code exist, the version numbers agree, and nothing that players
// may have in a save or craft has gone missing (released-ids.txt: add to it with every release, never take away).
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

if (args.Length < 1) { Console.WriteLine("usage: data-check <PentARA folder> [Kitten Space Agency folder]"); return 2; }
var mod = args[0];
var game = args.Length > 1 ? args[1] : Environment.GetEnvironmentVariable("KSA_DIR") ?? "";
var problems = new List<string>();
var checks = 0;
void Check(bool good, string problem) { checks++; if (!good) problems.Add(problem); }

// ---- the files mod.toml lists
var toml = File.ReadAllText(Path.Combine(mod, "mod.toml"));
var listed = Regex.Matches(toml, "\"([^\"]+\\.xml)\"").Select(m => m.Groups[1].Value).ToList();
var mine = new List<(string File, XElement Element)>();
foreach (var file in listed)
{
    var path = Path.Combine(mod, file);
    Check(File.Exists(path), $"mod.toml lists {file}, which is not there");
    if (!File.Exists(path)) continue;
    try { mine.AddRange(XDocument.Load(path, LoadOptions.SetLineInfo).Root!.DescendantsAndSelf().Select(e => (file, e))); }
    catch (Exception e) { Check(false, $"{file} does not load: {e.Message}"); }
}
string Where(string file, XElement e) => $"{file}:{((System.Xml.IXmlLineInfo)e).LineNumber}";

// ---- everything that can be pointed at: ids in the mod and the game, and the meshes inside the .glb files
var known = new HashSet<string>(StringComparer.Ordinal);
var gameKeys = new HashSet<string>();   // the LR91-P engines use pieces of the stock LR91
var core = Path.Combine(game, "Content", "Core");
var haveGame = Directory.Exists(core);
if (haveGame)
{
    foreach (var f in Directory.EnumerateFiles(core, "*.xml", SearchOption.AllDirectories))
        try
        {
            foreach (var e in XDocument.Load(f).Descendants())
            {
                if ((string?)e.Attribute("Id") is { } id) known.Add(id);
                if ((string?)e.Attribute("Key") is { } key) gameKeys.Add(key);
            }
        }
        catch { }
    foreach (var f in Directory.EnumerateFiles(core, "*.glb", SearchOption.AllDirectories)) known.UnionWith(Meshes(f));
}
else Console.WriteLine("The game was not found, so references are only checked when they start with the mod's own names.");

var seen = new Dictionary<string, string>();
foreach (var (file, e) in mine)
{
    if ((string?)e.Attribute("Id") is { } id)
    {
        known.Add(id);
        if (e.Attribute("Modify") == null) Check(seen.TryAdd($"{e.Name} {id}", Where(file, e)), $"{Where(file, e)}: {e.Name} {id} is also at {seen[$"{e.Name} {id}"]}");
    }
    if ((string?)e.Attribute("Path") is not { } relative) continue;
    var path = Path.Combine(mod, relative.Replace('/', Path.DirectorySeparatorChar));
    Check(ExistsExactly(path), $"{Where(file, e)}: file {relative} is not there (capitals count)");
    if (File.Exists(path) && path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) known.UnionWith(Meshes(path));
}

bool Own(string id) => id.StartsWith("PentARA") || id.StartsWith("OnyxRandomIsh");
foreach (var (file, e) in mine)
    foreach (var name in new[] { "Ref", "Parent" })
        if ((string?)e.Attribute(name) is { } target && (haveGame || Own(target)))
            Check(known.Contains(target), $"{Where(file, e)}: {e.Name} points at {target}, which does not exist");

// ---- inside a part: every KeyRef needs its Key, in the same file or on a stock piece
foreach (var group in mine.GroupBy(m => m.File))
{
    var keys = group.Select(m => (string?)m.Element.Attribute("Key")).Where(k => k != null).ToHashSet();
    foreach (var (file, e) in group)
        if ((string?)e.Attribute("KeyRef") is { } key) Check(keys.Contains(key) || gameKeys.Contains(key) || !haveGame, $"{Where(file, e)}: {e.Name} uses the key {key}, which nothing has");
}

// ---- variants: the game refuses one that changes anything but its SubParts, even the name
foreach (var (file, head) in mine.Where(m => m.Element.Name == "Part" && m.Element.Element("Variants") != null))
    foreach (var reference in head.Element("Variants")!.Elements("Part").Select(p => (string)p.Attribute("Ref")!))
    {
        if (reference == (string?)head.Attribute("Id")) continue;
        var variant = mine.FirstOrDefault(m => m.Element.Name == "Part" && (string?)m.Element.Attribute("Id") == reference).Element;
        if (variant == null) continue;   // already reported
        Check((string?)variant.Attribute("Parent") == (string?)head.Attribute("Id"), $"{Where(file, variant)}: variant {reference} needs Parent=\"{head.Attribute("Id")!.Value}\"");
        foreach (var extra in variant.Attributes().Where(a => a.Name != "Id" && a.Name != "Parent").Select(a => a.Name.ToString())
                                     .Concat(variant.Elements().Where(x => x.Name != "SubParts").Select(x => $"<{x.Name}>")))
            Check(false, $"{Where(file, variant)}: variant {reference} has its own {extra}; only <SubParts> may differ");
    }

foreach (var (_, e) in mine)
    foreach (var g in e.DescendantsAndSelf("Gimbal")) if ((string?)g.Attribute("Key") is { } key) known.Add(key);   // the code finds swivels by their key

// ---- names used in the code
var source = Path.Combine(mod, "ORI Code");
if (Directory.Exists(source))
    foreach (var f in Directory.EnumerateFiles(source, "*.cs"))
        foreach (Match m in Regex.Matches(File.ReadAllText(f), "(Key = )?\"(PentARA_\\w+)\""))   // a key is the code's own; a name can be the start of several
            Check(m.Groups[1].Success || known.Any(k => k.StartsWith(m.Groups[2].Value)), $"{Path.GetFileName(f)}: uses {m.Groups[2].Value}, which is not in the data files");

// ---- released ids
var idList = Path.Combine(mod, "tools", "data-check", "released-ids.txt");
if (File.Exists(idList))
{
    var own = mine.Select(m => (string?)m.Element.Attribute("Id")).ToHashSet();
    foreach (var id in File.ReadLines(idList).Select(l => l.Split('#')[0].Trim()).Where(l => l != ""))
        Check(own.Contains(id), $"{id} was in a release but is gone: crafts and saves that use it will break");
}
else Check(false, "tools/data-check/released-ids.txt is missing");

// ---- versions
var inToml = Regex.Match(toml, "(?m)^version\\s*=\\s*\"([^\"]+)\"").Groups[1].Value;
var main = Path.Combine(source, "ORIMod.cs");
if (File.Exists(main))
{
    var inCode = Regex.Match(File.ReadAllText(main), "Version = \"([^\"]+)\"").Groups[1].Value;
    Check(Regex.Replace(inCode, "-preview\\d*$", "") == inToml, $"the code says version {inCode}, mod.toml says {inToml}");
    if (inCode.EndsWith("-preview")) Console.WriteLine($"Note: still a preview version ({inCode}).");
}
var log = Path.Combine(mod, "CHANGELOG.md");
if (File.Exists(log))
{
    var newest = Regex.Match(File.ReadAllText(log), @"(?m)^## \\?\[([\d.]+)\](.*)$");
    Check(newest.Groups[1].Value == inToml, $"the changelog starts at {newest.Groups[1].Value}, mod.toml says {inToml}");
    if (newest.Groups[2].Value.Contains("not released")) Console.WriteLine("Note: the newest changelog entry has no date yet.");
}

foreach (var p in problems) Console.WriteLine($"PROBLEM  {p}");
Console.WriteLine(problems.Count == 0 ? $"All {checks} checks passed." : $"{problems.Count} of {checks} checks failed.");
return problems.Count == 0 ? 0 : 1;

// the names of the meshes and nodes inside a .glb
static IEnumerable<string> Meshes(string file)
{
    try
    {
        using var reader = new BinaryReader(File.OpenRead(file));
        if (reader.ReadUInt32() != 0x46546C67) return [];
        reader.ReadInt64();
        var length = reader.ReadInt32(); reader.ReadInt32();
        var json = JsonNode.Parse(Encoding.UTF8.GetString(reader.ReadBytes(length)))!;
        return new[] { "nodes", "meshes" }.SelectMany(k => json[k]?.AsArray() ?? []).Select(n => (string?)n!["name"]).OfType<string>().ToList();
    }
    catch { return []; }
}

// Windows does not care about capitals in file names, other systems do
static bool ExistsExactly(string path) =>
    File.Exists(path) && Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path)).Any(f => Path.GetFileName(f) == Path.GetFileName(path));
