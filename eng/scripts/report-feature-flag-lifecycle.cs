#:property RestorePackagesWithLockFile=false
#:property PublishAot=false
#:project ../../src/Explore.Application/Explore.Application.csproj

using System.Globalization;
using Explore.Application.Configuration;

var today = args.Length == 0 ? DateOnly.FromDateTime(DateTime.UtcNow)
    : DateOnly.ParseExact(args.Single(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
var defects = FeatureFlagCatalog.Inspect(FeatureFlagCatalog.All, today).ToArray();
foreach (var defect in defects) Console.Error.WriteLine(defect);
Console.WriteLine($"{today:yyyy-MM-dd}: {FeatureFlagCatalog.All.Count} decisions; {defects.Length} inventory defects.");
return defects.Length == 0 ? 0 : 1;
