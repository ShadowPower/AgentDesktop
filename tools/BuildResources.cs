using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Resources;
using System.Text.RegularExpressions;
using System.Xml.Linq;

// Keep the build usable with the .NET Framework compiler alone (no SDK resgen).
// Only string resources are accepted. Do not deserialize objects from .resx.
internal static class BuildResources
{
    private static readonly string[] Cultures = { "en", "zh-Hans", "zh-Hant" };

    private static int ParameterCount(string key, string text)
    {
        var indices = Regex.Matches(text, @"\{([0-9]+)\}").Cast<Match>()
            .Select(m => int.Parse(m.Groups[1].Value)).Distinct().OrderBy(i => i).ToArray();
        if (!indices.SequenceEqual(Enumerable.Range(0, indices.Length)))
            throw new FormatException(key + " requires consecutive placeholders starting at {0}.");
        string.Format(text, new object[indices.Length]);
        return indices.Length;
    }

    private static SortedDictionary<string, int> Compile(string culture)
    {
        var names = new SortedDictionary<string, int>(StringComparer.Ordinal);
        string file = "resources/Strings" + (culture == "en" ? "" : "." + culture) + ".resx";
        using (var writer = new ResourceWriter("bin/Strings." + culture + ".resources"))
        {
            foreach (var entry in XDocument.Load(file).Root.Elements("data"))
            {
                string key = (string)entry.Attribute("name");
                string text = (string)entry.Element("value");
                if (string.IsNullOrWhiteSpace(text) || !Regex.IsMatch(key, "^[A-Z][A-Za-z0-9]+$"))
                    throw new InvalidDataException(file + " invalid string " + key);
                names.Add(key, ParameterCount(key, text));
                writer.AddResource(key, text);
            }
        }
        return names;
    }

    private static void Generate(SortedDictionary<string, int> names, Version version)
    {
        var manifest = XDocument.Load("ui/Manager.manifest");
        manifest.Root.Element(manifest.Root.Name.Namespace + "assemblyIdentity")
            .SetAttributeValue("version", version + ".0");
        manifest.Save("bin/Manager.manifest");
        File.WriteAllText("bin/Version.g.cs",
            "[assembly: System.Reflection.AssemblyVersion(\"" + version + ".0\")]\n" +
            "[assembly: System.Reflection.AssemblyFileVersion(\"" + version + ".0\")]\n" +
            "[assembly: System.Reflection.AssemblyInformationalVersion(\"" + version + "\")]\n" +
            "[assembly: System.Reflection.AssemblyProduct(\"Agent Desktop\")]\n");
        using (var file = new StreamWriter("bin/Strings.g.cs"))
        {
            file.WriteLine("// Generated from resources/Strings.resx");
            file.WriteLine("internal static class Strings");
            file.WriteLine("{");
            foreach (var entry in names)
            {
                string name = entry.Key, value = "Language.Get(\"" + name + "\")";
                if (entry.Value == 0)
                    file.WriteLine("    public static string " + name + " { get { return " + value + "; } }");
                else
                {
                    var args = Enumerable.Range(0, entry.Value).Select(i => "arg" + i).ToArray();
                    string parameters = string.Join(", ", args.Select(a => "object " + a));
                    file.WriteLine("    public static string " + name + "(" + parameters +
                        ") { return string.Format(" + value + ", " + string.Join(", ", args) + "); }");
                }
            }
            file.WriteLine("}");
        }
    }

    private static int Main()
    {
        try
        {
            string source = File.ReadAllText("VERSION").Trim();
            var version = Version.Parse(source);
            if (version.ToString(3) != source || version.Major > 65534 || version.Minor > 65534 || version.Build > 65534)
                throw new FormatException("VERSION must have three components in 0..65534.");
            var reference = Compile(Cultures[0]);
            foreach (string culture in Cultures.Skip(1))
            {
                var names = Compile(culture);
                foreach (var key in reference.Keys.Union(names.Keys))
                    if (!names.ContainsKey(key) || !reference.ContainsKey(key) || names[key] != reference[key])
                        throw new InvalidDataException(culture + " missing key or placeholder mismatch: " + key);
            }
            Generate(reference, version);
            Console.WriteLine("Agent Desktop {0}: validated {1} keys in {2} languages.", version, reference.Count, Cultures.Length);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
