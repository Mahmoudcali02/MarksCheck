using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MarksCheck.Cli;
using MarksCheck.Models;

namespace MarksCheck.Services;

/// <summary>All MarksCheck data lives in one folder outside every coursework repository.</summary>
internal sealed class Storage
{
    private static readonly Regex ModulePattern = new("^[a-z0-9][a-z0-9_-]*$", RegexOptions.Compiled);

    public string Root { get; }
    public string BackupsDir => Path.Combine(Root, "backups");
    public string SourcesDir => Path.Combine(Root, "sources");

    public Storage(string root)
    {
        Root = root;
    }

    public static string ResolveRoot(Func<string, string?> env)
    {
        var configured = env("MARKSCHECK_HOME");
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured);
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "MarksCheck");
    }

    public static string NormaliseModule(string module)
    {
        var m = module.Trim().ToLowerInvariant();
        if (!ModulePattern.IsMatch(m))
            throw MarksCheckException.Usage($"'{module}' is not a valid module code. Use letters, digits, '-' or '_'.");
        return m;
    }

    public string RulesPath(string module, string kind) => Path.Combine(Root, $"{module}.{kind}.rules.json");
    public string HistoryPath(string module) => Path.Combine(Root, $"{module}.history.jsonl");

    public bool RulesExist(string module, string kind) => File.Exists(RulesPath(module, kind));

    public void Save(RuleFile file)
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(RulesPath(file.Module, file.Kind), JsonSerializer.Serialize(file, Json.Options) + "\n", new UTF8Encoding(false));
    }

    public RuleFile? Load(string module, string kind)
    {
        var path = RulesPath(module, kind);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<RuleFile>(File.ReadAllText(path), Json.Options)
                   ?? throw new JsonException("file is empty");
        }
        catch (JsonException ex)
        {
            throw MarksCheckException.MissingInput($"{path} is not a valid rule file ({ex.Message}). Run markscheck init --module {module} --force to rebuild it.");
        }
    }

    public RuleFile LoadRequired(string module, string kind)
    {
        return Load(module, kind)
               ?? throw MarksCheckException.MissingInput($"no rule files for {module}. Run markscheck init --module {module} first.");
    }

    /// <summary>Copies an existing rule file into backups/ with a timestamp. Returns the backup path, or null if there was nothing to copy.</summary>
    public string? Backup(string module, string kind, DateTime utcNow)
    {
        var source = RulesPath(module, kind);
        if (!File.Exists(source)) return null;
        Directory.CreateDirectory(BackupsDir);
        var stamp = utcNow.ToString("yyyy-MM-dd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var target = Path.Combine(BackupsDir, $"{module}.{kind}.rules.{stamp}.json");
        File.Copy(source, target, overwrite: true);
        return target;
    }

    public void SaveSource(string module, string name, string text)
    {
        Directory.CreateDirectory(SourcesDir);
        File.WriteAllText(Path.Combine(SourcesDir, $"{module}.{name}.txt"), text, new UTF8Encoding(false));
    }

    public IReadOnlyList<string> ListModules()
    {
        if (!Directory.Exists(Root)) return Array.Empty<string>();
        var modules = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Root, "*.rules.json"))
        {
            var name = Path.GetFileName(file);
            var parts = name.Split('.');
            if (parts.Length == 4 && Kinds.IsValid(parts[1])) modules.Add(parts[0]);
        }
        return modules.ToList();
    }
}
