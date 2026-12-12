using System.Diagnostics;
using System.Text;

namespace ISLAMU.ReleaseEngineering.Tests;

internal static class TestExecutable
{
    /// <summary>
    /// A child process creates the file, so this process never holds a write descriptor on it. A descriptor held here
    /// is inherited by any concurrent fork, and executing the file then fails with ETXTBSY (dotnet/runtime#58964).
    /// </summary>
    internal static void Write(string path, byte[] content)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllBytes(path, content);
            return;
        }

        string source = path + ".source";
        File.WriteAllBytes(source, content);
        using Process install = Process.Start("install", ["-m", "700", source, path]);
        install.WaitForExit();
        if (install.ExitCode != 0)
        {
            throw new InvalidOperationException($"install exited with code {install.ExitCode} while writing {path}.");
        }

        File.Delete(source);
    }

    internal static void Write(string path, string content) => Write(path, Encoding.UTF8.GetBytes(content));
}
