namespace Scheduler.UnitTests.Configuration;

public class NoSecretsInConfigTests
{
    [Fact]
    public void AC11_NoAppsettingsFile_ContainsADatabasePassword()
    {
        var src = Path.Combine(FindRepoRoot(), "src");

        var files = Directory.GetFiles(src, "appsettings*.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                     && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToList();
        var offenders = files
            .Where(f => File.ReadAllText(f).Contains("password", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(src, f));

        Assert.NotEmpty(files); // guard: the scan must actually find the config files
        Assert.Empty(offenders);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Scheduler.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Scheduler.sln not found above the test output folder.");
    }
}
