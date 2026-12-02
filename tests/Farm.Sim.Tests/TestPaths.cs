namespace Farm.Sim.Tests;

internal static class TestPaths
{
    public static string RepoRoot { get; } = FindRoot();

    public static string ContentDir => Path.Combine(RepoRoot, "content");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TheFarm.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root (TheFarm.slnx) not found.");
    }

    public static string NewTempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "farm-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }
}
