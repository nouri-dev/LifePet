using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

public class RoamingTests
{
    private static readonly PetRect Area = new(0, 0, 1920, 1040);
    private const double PetW = 300;
    private const double PetH = 360;

    [Fact]
    public void SeededPlanner_IsDeterministic()
    {
        var a = new RoamPlanner(seed: 42);
        var b = new RoamPlanner(seed: 42);
        var start = new PetPoint(1500, 650);
        for (var i = 0; i < 10; i++)
        {
            var planA = a.NextPlan(start, Area, PetW, PetH);
            var planB = b.NextPlan(start, Area, PetW, PetH);
            Assert.Equal(planA, planB);
            start = planA.Target;
        }
    }

    [Fact]
    public void Destinations_CoverWholeWorkArea_NotJustBottom()
    {
        var planner = new RoamPlanner(seed: 7);
        var current = new PetPoint(1500, 650);
        var heights = new List<double>();
        for (var i = 0; i < 60; i++)
        {
            var plan = planner.NextPlan(current, Area, PetW, PetH);
            heights.Add(plan.Target.Y);
            current = plan.Target;
        }
        var maxY = Area.Bottom - PetH;
        // Trips reach the top band and the bottom band, not one line.
        Assert.Contains(heights, y => y < maxY / 3);
        Assert.Contains(heights, y => y > maxY * 2 / 3);
        Assert.True(heights.Distinct().Count() > 30);
    }

    [Fact]
    public void WholeCurve_StaysInsideWorkArea()
    {
        var planner = new RoamPlanner(seed: 99);
        var current = new PetPoint(100, 100);
        for (var i = 0; i < 50; i++)
        {
            var plan = planner.NextPlan(current, Area, PetW, PetH);
            for (var step = 0; step <= 20; step++)
            {
                var p = RoamPlanner.Sample(current, plan, step / 20.0);
                Assert.InRange(p.X, Area.Left, Area.Right - PetW);
                Assert.InRange(p.Y, Area.Top, Area.Bottom - PetH);
            }
            current = plan.Target;
        }
    }

    [Fact]
    public void Plans_VarySpeedPauseAndSometimesHop()
    {
        var planner = new RoamPlanner(seed: 3);
        var current = new PetPoint(800, 300);
        var durations = new HashSet<double>();
        var pauses = new HashSet<double>();
        var hops = 0;
        for (var i = 0; i < 60; i++)
        {
            var plan = planner.NextPlan(current, Area, PetW, PetH);
            durations.Add(Math.Round(plan.DurationSeconds, 3));
            pauses.Add(Math.Round(plan.PauseSeconds, 3));
            if (plan.HopHeight > 0) hops++;
            Assert.InRange(plan.DurationSeconds, 1.2, 9.0);
            Assert.InRange(plan.PauseSeconds, 2, 9);
            Assert.Contains(plan.LookDirection, new[] { -1, 1 });
            current = plan.Target;
        }
        Assert.True(durations.Count > 10);
        Assert.True(pauses.Count > 10);
        Assert.InRange(hops, 1, 59); // sometimes, not always
    }

    [Fact]
    public void Sample_StartsAndEndsAtTripEnds_AndFacesTravel()
    {
        var from = new PetPoint(100, 500);
        var plan = new RoamPlan(
            Target: new PetPoint(1200, 200),
            Control: new PetPoint(650, 650),
            DurationSeconds: 4, PauseSeconds: 3,
            LookDirection: 1, HopHeight: 0);
        Assert.Equal(from, RoamPlanner.Sample(from, plan, 0));
        Assert.Equal(plan.Target, RoamPlanner.Sample(from, plan, 1));
        // Curved: midpoint is not on the straight line.
        var mid = RoamPlanner.Sample(from, plan, 0.5);
        Assert.NotEqual((from.Y + plan.Target.Y) / 2, mid.Y);
        Assert.Equal(1, RoamPlanner.FacingAt(from, plan, 0.1));
        var back = plan with { Target = new PetPoint(50, 200), LookDirection = -1 };
        Assert.Equal(-1, RoamPlanner.FacingAt(
            new PetPoint(1200, 200), back, 0.9));
    }

    [Theory]
    [InlineData(true, false, false, PetVisualState.Normal, PetCondition.Happy, PetLocation.OutsideDesktop, true)]
    [InlineData(true, false, false, PetVisualState.Working, PetCondition.Hungry, PetLocation.OutsideDesktop, true)]
    [InlineData(false, false, false, PetVisualState.Normal, PetCondition.Happy, PetLocation.OutsideDesktop, false)] // movement off
    [InlineData(true, true, false, PetVisualState.Normal, PetCondition.Happy, PetLocation.OutsideDesktop, false)]  // dragging
    [InlineData(true, false, true, PetVisualState.Normal, PetCondition.Happy, PetLocation.OutsideDesktop, false)]  // lock/sleeping on app
    [InlineData(true, false, false, PetVisualState.Sleepy, PetCondition.Happy, PetLocation.OutsideDesktop, false)] // sleepy
    [InlineData(true, false, false, PetVisualState.Normal, PetCondition.Sick, PetLocation.OutsideDesktop, false)]
    [InlineData(true, false, false, PetVisualState.Normal, PetCondition.Critical, PetLocation.OutsideDesktop, false)]
    [InlineData(true, false, false, PetVisualState.Normal, PetCondition.Dead, PetLocation.OutsideDesktop, false)]
    [InlineData(true, false, false, PetVisualState.Normal, PetCondition.Happy, PetLocation.Home, false)]
    [InlineData(true, false, false, PetVisualState.Normal, PetCondition.Happy, PetLocation.SleepingOnApp, false)]
    public void CanRoam_Gates(
        bool movement, bool dragging, bool locked, PetVisualState visual,
        PetCondition condition, PetLocation location, bool expected) =>
        Assert.Equal(expected, RoamPlanner.CanRoam(new RoamContext(
            movement, dragging, locked, visual, condition, location)));
}

public class GameLocatorTests
{
    // Fake file system: a set of existing paths + Godot exes per folder.
    private sealed class FakeFs
    {
        public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> GodotByFolder { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public GameLaunch? Find(string? configured, string appDir, string cwd) =>
            GameLocator.Find(configured, appDir, cwd,
                Files.Contains,
                folder => GodotByFolder.GetValueOrDefault(folder) ?? new List<string>());

        public string AddProject(string repoRoot)
        {
            var gameDir = Path.Combine(repoRoot, "apps", "game-godot");
            Files.Add(Path.Combine(gameDir, "project.godot"));
            return gameDir;
        }
    }

    private static readonly string Repo = Path.Combine(
        Path.GetTempPath(), "lifepet-repo");
    private static readonly string AppDir = Path.Combine(
        Repo, "src", "LifePet.App", "bin", "Release", "net10.0-windows");
    private static readonly string Elsewhere = Path.Combine(
        Path.GetTempPath(), "somewhere-else");

    [Fact]
    public void ConfiguredGodotInDownloads_PairsWithRepoProject()
    {
        var fs = new FakeFs();
        var gameDir = fs.AddProject(Repo);
        var godot = Path.Combine(Elsewhere, "Godot_v4.8-stable_win64.exe");
        fs.Files.Add(godot);
        var launch = fs.Find(godot, AppDir, Repo);
        Assert.NotNull(launch);
        Assert.Equal(godot, launch!.Exe);
        Assert.Equal($"--path \"{gameDir}\"", launch.Args);
    }

    [Fact]
    public void StaleConfiguredPath_FallsBackToSearch()
    {
        var fs = new FakeFs();
        var gameDir = fs.AddProject(Repo);
        var godot = Path.Combine(gameDir, "Godot_v4.8-stable_win64.exe");
        fs.GodotByFolder[gameDir] = new List<string> { godot };
        var launch = fs.Find(
            Path.Combine(Elsewhere, "Godot_old.exe"), AppDir, Elsewhere);
        Assert.NotNull(launch);
        Assert.Equal(godot, launch!.Exe);
    }

    [Fact]
    public void FindsGame_FromCurrentDirectoryAncestors()
    {
        // User runs from inside the repo (cwd = repo root or deeper),
        // app folder somewhere unrelated.
        var fs = new FakeFs();
        var gameDir = fs.AddProject(Repo);
        var exported = Path.Combine(gameDir, "LifePetGame.exe");
        fs.Files.Add(exported);
        var launch = fs.Find("", Elsewhere, Path.Combine(Repo, "src"));
        Assert.NotNull(launch);
        Assert.Equal(exported, launch!.Exe);
        Assert.Equal("", launch.Args);
    }

    [Fact]
    public void FindsGodotBesideApp_AndExportedBesideApp()
    {
        var fs = new FakeFs();
        var gameDir = fs.AddProject(Repo);
        var beside = Path.Combine(AppDir, "Godot_v4.8-stable_win64.exe");
        fs.GodotByFolder[AppDir] = new List<string> { beside };
        var launch = fs.Find("", AppDir, Elsewhere);
        Assert.NotNull(launch);
        Assert.Equal(beside, launch!.Exe);
        Assert.Equal($"--path \"{gameDir}\"", launch.Args);

        var fs2 = new FakeFs();
        var exported = Path.Combine(AppDir, "LifePetGame.exe");
        fs2.Files.Add(exported);
        Assert.Equal(exported, fs2.Find("", AppDir, Elsewhere)!.Exe);
    }

    [Fact]
    public void NothingFound_ReturnsNull_AndExpectedFolderIsExact()
    {
        var fs = new FakeFs();
        Assert.Null(fs.Find("", AppDir, Elsewhere));
        var expected = GameLocator.ExpectedGodotFolder(
            AppDir, Elsewhere, fs.Files.Contains);
        Assert.Equal(Path.Combine(Elsewhere, "apps", "game-godot"), expected);

        // When the project exists but no exe does, the hint is its folder.
        var gameDir = fs.AddProject(Repo);
        Assert.Null(fs.Find("", AppDir, Repo));
        Assert.Equal(gameDir, GameLocator.ExpectedGodotFolder(
            AppDir, Repo, fs.Files.Contains));
    }

    [Theory]
    [InlineData("Godot_v4.8-stable_win64.exe", true)]
    [InlineData("godot.exe", true)]
    [InlineData("LifePetGame.exe", true)]
    [InlineData("notepad.exe", false)]
    [InlineData("Godot_v4.8.zip", false)]
    public void IsGameExecutableName_AcceptsOnlyGodotOrExported(
        string name, bool expected) =>
        Assert.Equal(expected, GameLocator.IsGameExecutableName(
            Path.Combine(Elsewhere, name)));
}
