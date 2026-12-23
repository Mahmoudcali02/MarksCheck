using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MarksCheck.Services;

internal static class GitRunner
{
    /// <summary>Runs git in a folder. Returns null when git is not installed or the command fails.</summary>
    public static string? Run(string workDir, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("git")
            {
                WorkingDirectory = workDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var process = Process.Start(psi);
            if (process is null) return null;
            process.StandardInput.Close();
            var stderr = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            _ = stderr.Result;
            return process.ExitCode == 0 ? stdout : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public static string? CurrentCommit(string workDir) => Run(workDir, "rev-parse", "--short", "HEAD")?.Trim() is { Length: > 0 } c ? c : null;
}
