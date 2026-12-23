using System.Text;
using System.Text.Json;
using MarksCheck.Models;

namespace MarksCheck.Services;

internal sealed class CodebaseFile
{
    public string RelativePath { get; init; } = "";
    public string Content { get; init; } = "";
    public int Priority { get; init; }
}

internal sealed class CodebaseSnapshot
{
    public List<CodebaseFile> Files { get; } = new();
    public List<SkippedFile> Skipped { get; } = new();
    public long TotalBytes { get; set; }

    /// <summary>The blocks sent to the model, one per file.</summary>
    public string ToPrompt()
    {
        var sb = new StringBuilder();
        foreach (var f in Files)
        {
            sb.Append("===== FILE: ").Append(f.RelativePath).AppendLine(" =====");
            sb.AppendLine(f.Content.TrimEnd());
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public string? SkippedWarning()
    {
        if (Skipped.Count == 0) return null;
        var kb = (long)Math.Round(Skipped.Sum(s => s.Bytes) / 1024.0);
        var noun = Skipped.Count == 1 ? "file" : "files";
        return $"{Skipped.Count} {noun} ({kb} KB) {(Skipped.Count == 1 ? "was" : "were")} not sent, see --json for the list.";
    }
}

internal static class CodebaseReader
{
    public const long MaxFileBytes = 200 * 1024;
    public const long MaxTotalBytes = 1500 * 1024;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".py", ".ipynb", ".js", ".ts", ".tsx", ".jsx", ".java", ".kt", ".go", ".rs", ".c", ".cpp", ".h", ".hpp",
        ".r", ".rb", ".php", ".sql", ".html", ".css", ".json", ".yaml", ".yml", ".toml", ".md", ".txt", ".csproj", ".sln",
    };

    private static readonly HashSet<string> ConfigExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".yaml", ".yml", ".toml", ".csproj", ".sln", ".md", ".txt",
    };

    private static readonly HashSet<string> SkipFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", ".venv", "venv", "__pycache__", ".idea", ".vs", ".vscode", "dist", "build",
    };

    public static CodebaseSnapshot Read(string root)
    {
        var snapshot = new CodebaseSnapshot();
        var candidates = ListFiles(root);
        var sized = new List<(string Rel, string Full, int Priority)>();

        foreach (var rel in candidates)
        {
            if (!IsAllowed(rel)) continue;
            var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) continue;
            sized.Add((rel, full, Classify(rel)));
        }

        foreach (var (rel, full, priority) in sized.OrderBy(s => s.Priority).ThenBy(s => s.Rel, StringComparer.Ordinal))
        {
            var info = new FileInfo(full);
            if (info.Length > MaxFileBytes)
            {
                snapshot.Skipped.Add(new SkippedFile { Path = rel, Bytes = info.Length, Reason = "larger than 200 KB" });
                continue;
            }
            if (IsBinary(full)) continue;

            string content;
            try
            {
                content = File.ReadAllText(full, Encoding.UTF8);
            }
            catch (IOException)
            {
                continue;
            }

            if (rel.EndsWith(".ipynb", StringComparison.OrdinalIgnoreCase))
                content = NotebookToText(content);

            var bytes = Encoding.UTF8.GetByteCount(content);
            if (snapshot.TotalBytes + bytes > MaxTotalBytes)
            {
                snapshot.Skipped.Add(new SkippedFile { Path = rel, Bytes = bytes, Reason = "total size limit of 1.5 MB reached" });
                continue;
            }

            snapshot.TotalBytes += bytes;
            snapshot.Files.Add(new CodebaseFile { RelativePath = rel, Content = content, Priority = priority });
        }

        return snapshot;
    }

    /// <summary>Keeps only the cell sources of a notebook, dropping outputs and images.</summary>
    public static string NotebookToText(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("cells", out var cells) || cells.ValueKind != JsonValueKind.Array)
                return "";
            var sb = new StringBuilder();
            var n = 0;
            foreach (var cell in cells.EnumerateArray())
            {
                n++;
                sb.Append("# cell ").Append(n).Append('\n');
                if (cell.TryGetProperty("source", out var source))
                {
                    if (source.ValueKind == JsonValueKind.String)
                        sb.Append(source.GetString());
                    else if (source.ValueKind == JsonValueKind.Array)
                        foreach (var line in source.EnumerateArray()) sb.Append(line.GetString());
                }
                sb.Append("\n\n");
            }
            return sb.ToString();
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private static List<string> ListFiles(string root)
    {
        var listed = GitRunner.Run(root, "-c", "core.quotepath=off", "ls-files", "-z", "--cached", "--others", "--exclude-standard");
        if (listed is not null)
        {
            return listed.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => p.Replace('\\', '/'))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
        var files = new List<string>();
        Walk(root, root, files);
        return files;
    }

    private static void Walk(string root, string dir, List<string> files)
    {
        foreach (var file in Directory.EnumerateFiles(dir))
            files.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            var name = Path.GetFileName(sub);
            if (name.StartsWith('.') || SkipFolders.Contains(name)) continue;
            Walk(root, sub, files);
        }
    }

    private static bool IsAllowed(string rel)
    {
        var name = Path.GetFileName(rel);
        if (string.Equals(name, "Dockerfile", StringComparison.OrdinalIgnoreCase)) return true;
        return Extensions.Contains(Path.GetExtension(name));
    }

    private static bool IsBinary(string path)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[8192];
        var read = stream.Read(buffer, 0, buffer.Length);
        return Array.IndexOf(buffer, (byte)0, 0, read) >= 0;
    }

    /// <summary>0 = README, 1 = source, 2 = tests, 3 = configuration and data.</summary>
    internal static int Classify(string rel)
    {
        var name = Path.GetFileName(rel);
        if (name.StartsWith("readme", StringComparison.OrdinalIgnoreCase)) return 0;

        var segments = rel.Split('/');
        var isTest = segments.Take(segments.Length - 1).Any(s =>
                         s.Equals("test", StringComparison.OrdinalIgnoreCase)
                         || s.Equals("tests", StringComparison.OrdinalIgnoreCase)
                         || s.Equals("__tests__", StringComparison.OrdinalIgnoreCase)
                         || s.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase))
                     || name.StartsWith("test_", StringComparison.OrdinalIgnoreCase)
                     || Path.GetFileNameWithoutExtension(name).EndsWith("_test", StringComparison.OrdinalIgnoreCase)
                     || Path.GetFileNameWithoutExtension(name).EndsWith(".test", StringComparison.OrdinalIgnoreCase)
                     || Path.GetFileNameWithoutExtension(name).EndsWith("Tests", StringComparison.Ordinal);
        if (isTest) return 2;

        if (string.Equals(name, "Dockerfile", StringComparison.OrdinalIgnoreCase)
            || ConfigExtensions.Contains(Path.GetExtension(name)))
            return 3;

        return 1;
    }
}
