using MarksCheck.Commands;
using MarksCheck.Services;

namespace MarksCheck.Tests;

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "markscheck-test-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string Write(string relative, string content)
    {
        var full = System.IO.Path.Combine(Path, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Path, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal static class Fixtures
{
    public static string Path(string relative) =>
        System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
            File.Copy(f, System.IO.Path.Combine(to, System.IO.Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from))
            CopyDir(d, System.IO.Path.Combine(to, System.IO.Path.GetFileName(d)));
    }
}

internal static class Git
{
    public static void Run(string dir, params string[] args)
    {
        var output = GitRunner.Run(dir, args);
        Assert.NotNull(output);
    }

    public static void Init(string dir)
    {
        Run(dir, "init", "-q");
        Run(dir, "config", "user.email", "test@example.com");
        Run(dir, "config", "user.name", "Test");
    }
}

internal static class Ctx
{
    public static CommandContext Make(string cwd, string home, Func<double?, MarksCheck.Ai.IAiClient>? ai = null,
        Dictionary<string, string?>? env = null, string stdin = "", StringWriter? output = null)
    {
        env ??= new();
        return new CommandContext
        {
            Out = output ?? new StringWriter(),
            Err = new StringWriter(),
            In = new StringReader(stdin),
            Env = k => env.TryGetValue(k, out var v) ? v : null,
            Cwd = cwd,
            Storage = new Storage(home),
            AiFactory = ai,
            Clock = () => new DateTime(2026, 12, 23, 20, 1, 0, DateTimeKind.Utc),
        };
    }
}
