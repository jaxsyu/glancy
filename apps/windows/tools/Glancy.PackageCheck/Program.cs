using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

// Read PE metadata without loading any code from the candidate. Run both
// before Setup is compiled on an isolated copy when testing the package checks.
if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: Glancy.PackageCheck <fresh publish directory> <preview project.assets.json>");
    return 2;
}
try
{
    Check(Path.GetFullPath(args[0]), Path.GetFullPath(args[1]));
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or JsonException or BadImageFormatException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static void Require(bool condition, string failure)
{
    if (!condition) throw new InvalidDataException(failure);
}

static string Hash(string file)
{
    using var content = File.OpenRead(file);
    return Convert.ToHexStringLower(SHA256.HashData(content));
}

static IEnumerable<string> Files(string folder)
{
    foreach (var file in new DirectoryInfo(folder).EnumerateFileSystemInfos())
    {
        Require(!file.Attributes.HasFlag(FileAttributes.ReparsePoint), "Unexpected link in the release tree.");
        if (file is DirectoryInfo sub)
        {
            foreach (var child in Files(sub.FullName)) yield return child;
        }
        else yield return file.FullName;
    }
}

static void Check(string root, string restore)
{
    var entries = Files(root).ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), f => f,
        StringComparer.Ordinal);
    var hashes = entries.ToDictionary(e => e.Key, e => Hash(e.Value));
    var allow = new HashSet<string>(StringComparer.Ordinal)
    {
        "Glancy.exe", "Glancy.dll", "Glancy.runtimeconfig.json", "Glancy.deps.json", "Glancy.Render.exe",
        "Glancy.Preview.exe", "Glancy.Preview.dll", "Glancy.Preview.runtimeconfig.json", "Glancy.Preview.deps.json",
        "Glancy.PreviewHandler.dll", "pdfium.dll", "webp.dll", "Markdig.dll"
    };
    foreach (var name in allow)
    {
        Require(entries.ContainsKey(name), "Missing release component " + name);
        if (!name.EndsWith(".exe") && name != "Glancy.PreviewHandler.dll") continue;
        using var stream = File.OpenRead(entries[name]);
        using var binary = new PEReader(stream);
        Require(binary.PEHeaders.CoffHeader.Machine == Machine.Amd64, "Expected x64 " + name);
        if (name == "Glancy.PreviewHandler.dll") VerifyHandler(binary);
        else if (name != "Glancy.Render.exe")
        {
            // The SDK apphost has a fixed slot for the managed entry point.
            var entry = Encoding.UTF8.GetBytes(Path.ChangeExtension(name, ".dll") + "\0");
            Require(!binary.PEHeaders.IsDll && File.ReadAllBytes(entries[name]).AsSpan().IndexOf(entry) >= 0,
                "Unexpected apphost binding for " + name);
        }
    }
    Require(hashes["pdfium.dll"] == "f8cea576810eeec19bb58c26a9119759c50d9e418d6be39057e6b1437ef7f760", "Unexpected PDFium.");
    Require(hashes["webp.dll"] == "188acff0ce3df371cc665aceb5db12a76ab26c5bad717977a96e38c9bfeac141", "Unexpected WebP.");
    Require(hashes["Markdig.dll"] == "42d6c10c7359a6512310ecc0ce4d28e1109a1c528d8530b87e27d1ff59c9036b", "Unexpected Markdig.");

    string Row(string name) => hashes[name] + "  " + name + "\n";
    var notices = entries.Keys.Where(n => n.StartsWith("Notices/PDFium/", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal).ToArray();
    string text = string.Concat(notices.Select(Row));
    Require(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))) ==
        "26157b669ab910470cfdf2064eec2f75fccc1acb7afd95e348910fcda6551d31",
        "PDFium 8244 license, version or build arguments changed.");
    allow.UnionWith(notices);

    // Resolve the actual runtime patch from the self-contained application.
    // Every framework file must come from the corresponding restored pack.
    using var assets = JsonDocument.Parse(File.ReadAllBytes(restore));
    var roots = assets.RootElement.GetProperty("packageFolders").EnumerateObject().Select(p => p.Name).ToArray();
    var packages = new Dictionary<string, List<string>>(StringComparer.Ordinal);
    var frameworks = new Dictionary<string, string>();
    foreach (var app in new[] { "Glancy", "Glancy.Preview" })
    {
        using var config = JsonDocument.Parse(File.ReadAllBytes(entries[app + ".runtimeconfig.json"]));
        var options = config.RootElement.GetProperty("runtimeOptions");
        Require(options.GetProperty("tfm").GetString() == "net10.0", "Expected .NET 10.");
        var versions = options.GetProperty("includedFrameworks").EnumerateArray().ToDictionary(
            f => f.GetProperty("name").GetString()!, f => f.GetProperty("version").GetString()!);
        Require(versions.Count == 2 && versions.ContainsKey("Microsoft.WindowsDesktop.App") &&
            versions.ContainsKey("Microsoft.NETCore.App"), "Both runtime packs are required.");
        if (app == "Glancy") frameworks = versions;
        else Require(versions.All(k => frameworks.Contains(k)), "Runtime versions differ.");
        using var deps = JsonDocument.Parse(File.ReadAllBytes(entries[app + ".deps.json"]));
        Require(deps.RootElement.GetProperty("runtimeTarget").GetProperty("name").GetString() ==
            ".NETCoreApp,Version=v10.0/win-x64", "Unexpected runtime target.");
        var libraries = deps.RootElement.GetProperty("libraries").EnumerateObject().Select(p => p.Name).ToHashSet();
        var expected = new HashSet<string> { "Markdig/1.8.0", "Glancy/0.3.0" };
        if (app != "Glancy") expected.Add("Glancy.Preview/0.3.0");
        expected.UnionWith(versions.Select(v => $"runtimepack.{v.Key}.Runtime.win-x64/{v.Value}"));
        Require(libraries.SetEquals(expected), "Unknown library or missing dependency in " + app);
        Managed(entries[app + ".dll"], app, hashes["Glancy.Render.exe"], versions);
    }

    foreach (var (name, version) in frameworks)
    {
        var dir = Path.Combine(name.ToLowerInvariant() + ".runtime.win-x64", version);
        var pack = roots.Select(p => Path.Combine(p, dir)).First(Directory.Exists);
        var list = XDocument.Load(Path.Combine(pack, "data", "RuntimeList.xml"));
        foreach (var file in list.Root!.Elements("File"))
        {
            string? profile = (string?)file.Attribute("Profile");
            if (name == "Microsoft.WindowsDesktop.App" && profile?.Split(';').Contains("WPF") != true) continue;
            var path = (string)file.Attribute("Path")!;
            string target = Path.GetFileName(path);
            if ((string?)file.Attribute("Type") == "Resources")
                target = Path.GetFileName(Path.GetDirectoryName(path)) + "/" + target;
            if (!packages.TryGetValue(target, out var alternatives)) packages[target] = alternatives = [];
            alternatives.Add(Path.Combine(pack, path));
        }
    }
    foreach (var (key, sources) in packages)
    {
        Require(hashes.TryGetValue(key, out string? value) && sources.Any(p => Hash(p) == value),
            "Missing or changed runtime file " + key);
        allow.Add(key);
    }
    foreach (var name in entries.Keys) Require(allow.Contains(name), "Unexpected release file " + name);
    foreach (var name in allow.Order(StringComparer.Ordinal)) Console.Write(Row(name));
}

// IMAGE_EXPORT_DIRECTORY stores the number of names at byte 24 and
// the address of the array of name RVAs at byte 32.
static void VerifyHandler(PEReader binary)
{
    const string failure = "Missing preview COM server exports.";
    var directory = binary.PEHeaders.PEHeader!.ExportTableDirectory;
    Require(binary.PEHeaders.IsDll && directory.Size >= 40, failure);
    var reader = binary.GetSectionData(directory.RelativeVirtualAddress).GetReader();
    reader.Offset = 24;
    Require(reader.ReadInt32() == 2, failure);
    reader.Offset = 32;
    var names = binary.GetSectionData(reader.ReadInt32()).GetReader();
    foreach (var expected in new[] { "DllCanUnloadNow", "DllGetClassObject" })
    {
        var name = binary.GetSectionData(names.ReadInt32()).GetReader();
        Require(name.ReadUTF8(expected.Length) == expected && name.ReadByte() == 0, failure);
    }
}

static void Managed(string file, string name, string renderer, Dictionary<string, string> versions)
{
    using var stream = File.OpenRead(file);
    using var pe = new PEReader(stream);
    var metadata = pe.GetMetadataReader();
    var clr = pe.PEHeaders.CorHeader!;
    Require(pe.PEHeaders.CoffHeader.Machine == Machine.Amd64 && clr.ManagedNativeHeaderDirectory.Size == 0 &&
        metadata.GetString(metadata.GetAssemblyDefinition().Name) == name, "Expected ordinary x64 IL for " + name);
    foreach (var handle in metadata.AssemblyReferences)
    {
        string dependency = metadata.GetString(metadata.GetAssemblyReference(handle).Name);
        Require(!dependency.StartsWith("System.IO.Pipes", StringComparison.Ordinal) &&
            !dependency.StartsWith("Glancy.Diag", StringComparison.Ordinal), "Unexpected diagnostic dependency.");
    }
    foreach (var handle in metadata.MethodDefinitions)
    {
        string method = metadata.GetString(metadata.GetMethodDefinition(handle).Name);
        Require(!method.StartsWith("DiagOn", StringComparison.Ordinal) &&
            !method.StartsWith("get_Diag", StringComparison.Ordinal) &&
            method is not ("StartDiagnostics" or "DiagResources" or "CheckAfterClose"),
            "Diagnostic method in " + name);
    }
    if (name != "Glancy") return;
    var resources = metadata.ManifestResources.Select(h => metadata.GetManifestResource(h))
        .ToDictionary(r => metadata.GetString(r.Name));
    string core = versions["Microsoft.NETCore.App"];
    foreach (var key in new[] { "Glancy (MIT)", "Markdig 1.8.0", "QuickJS-NG 0.19.0", "Zig runtime",
        "MinGW-w64 runtime", "WebP 1.6.0", "Prism 1.30.0", "Mermaid 13.0.0", "Microsoft .NET " + core,
        "Third-party notices for .NET " + core, "Microsoft Windows Desktop " + versions["Microsoft.WindowsDesktop.App"] })
    {
        var match = resources.Keys.FirstOrDefault(k => k.StartsWith("Notices/" + key, StringComparison.Ordinal));
        Require(match != null && Content(match).Length > 100, "Missing license for " + key);
    }
    Require(Encoding.UTF8.GetString(Content("Glancy.Render.sha256")).Trim().TrimStart('\uFEFF')
        .Equals(renderer, StringComparison.OrdinalIgnoreCase), "The bundled render worker does not match its manifest.");

    byte[] Content(string key)
    {
        var resource = resources[key];
        var offset = checked(clr.ResourcesDirectory.RelativeVirtualAddress + (int)resource.Offset);
        var reader = pe.GetSectionData(offset).GetReader();
        return reader.ReadBytes(reader.ReadInt32());
    }
}
