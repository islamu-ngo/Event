using System.Globalization;
using BenchmarkDotNet.Running;

namespace Event.Benchmarks;

public class Program
{
    private const string RequireCompletedOption = "--require-completed";

    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != RequireCompletedOption)
        {
            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
            return 0;
        }

        if (args.Length < 2 || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int expected) || expected <= 0)
        {
            Console.Error.WriteLine($"{RequireCompletedOption} requires a positive integer.");
            return 2;
        }

        var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args[2..]).ToArray();
        var reports = summaries.SelectMany(summary => summary.Reports).ToArray();
        var completed = reports.Count(report => report.Success && report.GetResultRuns().Count > 0);
        var hasCriticalValidationErrors = summaries.Any(summary => summary.HasCriticalValidationErrors);

        if (hasCriticalValidationErrors || reports.Length != expected || completed != expected)
        {
            Console.Error.WriteLine($"Benchmark gate failed: expected {expected} completed reports, completed {completed}.");
            return 1;
        }

        return 0;
    }
}
