using System.Diagnostics;

namespace Event.API.IntegrationTests.Authentication;

[NotInParallel("SecurityInfra")]
public sealed class EmergencyAdminProvisionerHelpTests
{
    [Test]
    public async Task EmergencyProvisionerHelpRunsWithoutDatabaseCredentials()
    {
        string repositoryRoot = Path.GetFullPath(
            "../../../../../",
            AppContext.BaseDirectory);
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = repositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add("--file");
        startInfo.ArgumentList.Add("eng/tools/EmergencyAdminProvisioner.cs");
        // The API test build already includes Persistence and the three provider migration assemblies.
        startInfo.ArgumentList.Add("--configuration");
        startInfo.ArgumentList.Add("Release");
        startInfo.ArgumentList.Add("--property");
        startInfo.ArgumentList.Add("BuildProjectReferences=false");
        startInfo.ArgumentList.Add("--");
        startInfo.ArgumentList.Add("--help");
        foreach (string name in startInfo.Environment.Keys.Where(name =>
                     name.StartsWith("DATABASE_", StringComparison.OrdinalIgnoreCase)
                     || name.StartsWith("Database:", StringComparison.OrdinalIgnoreCase)).ToArray())
            startInfo.Environment.Remove(name);
        using var process = new Process { StartInfo = startInfo };
        process.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
        Task<string> errorTask = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await Task.WhenAll(outputTask, errorTask, process.WaitForExitAsync(timeout.Token));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
        string output = await outputTask;
        string error = await errorTask;

        await Assert.That(process.ExitCode).IsEqualTo(0)
            .Because(error);
        await Assert.That(output).Contains("--grant-did");
        await Assert.That(output).DoesNotContain("DATABASE_PASSWORD");
    }
}
