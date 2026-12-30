using LifePet.Core;
using Xunit;

namespace LifePet.Core.Tests;

public class LocationTests
{
    private static PetState Outside(double happiness = 70, double hunger = 30, double energy = 80) =>
        new()
        {
            Location = PetLocation.OutsideDesktop,
            Happiness = happiness,
            Hunger = hunger,
            Energy = energy,
        };

    [Fact]
    public void HappyPetComesHomeWhenWhistled()
    {
        Assert.Equal(WhistleHomeOutcome.ComesHome,
            LocationRules.WhistleHome(Outside()));
    }

    [Fact]
    public void PetAlreadyHomeStaysHome()
    {
        var state = Outside();
        state.Location = PetLocation.Home;
        Assert.Equal(WhistleHomeOutcome.AlreadyHome,
            LocationRules.WhistleHome(state));
    }

    [Fact]
    public void SulkingPetRefuses()
    {
        Assert.Equal(WhistleHomeOutcome.RefusesMood,
            LocationRules.WhistleHome(Outside(happiness: 10)));
    }

    [Fact]
    public void StarvingPetRefuses()
    {
        Assert.Equal(WhistleHomeOutcome.RefusesMood,
            LocationRules.WhistleHome(Outside(hunger: 95)));
    }

    [Fact]
    public void TiredUnhappyPetRefusesFromTiredness()
    {
        Assert.Equal(WhistleHomeOutcome.RefusesTired,
            LocationRules.WhistleHome(Outside(happiness: 30, energy: 10)));
    }

    [Fact]
    public void DeadPetDoesNotCome()
    {
        var state = Outside();
        state.IsDead = true;
        Assert.Equal(WhistleHomeOutcome.Dead, LocationRules.WhistleHome(state));
    }

    [Fact]
    public void SleepingOnAppPetCanBeWhistledHome()
    {
        var state = Outside();
        state.Location = PetLocation.SleepingOnApp;
        Assert.Equal(WhistleHomeOutcome.ComesHome,
            LocationRules.WhistleHome(state));
    }

    [Theory]
    [InlineData(PetLocation.Home, false)]
    [InlineData(PetLocation.OutsideDesktop, true)]
    [InlineData(PetLocation.SleepingOnApp, true)]
    public void DesktopBodyVisibleEverywhereExceptHome(
        PetLocation location, bool visible) =>
        Assert.Equal(visible, LocationRules.IsDesktopBodyVisible(location));

    [Theory]
    [InlineData(PetLocation.Home, PetLocation.OutsideDesktop)]
    [InlineData(PetLocation.OutsideDesktop, PetLocation.OutsideDesktop)]
    [InlineData(PetLocation.SleepingOnApp, PetLocation.SleepingOnApp)]
    public void DesktopWhistleAlwaysLeavesBodyVisible(
        PetLocation from, PetLocation expected)
    {
        // v0.0.10 regression: after a whistle the pet turned invisible
        // (only two eyes remained). Whatever the starting location,
        // the body must be fully visible after whistling.
        var (location, bodyVisible) = LocationRules.WhistleDesktop(from);
        Assert.Equal(expected, location);
        Assert.True(bodyVisible);
    }

    [Fact]
    public void LocationSurvivesPersistenceRoundTrip()
    {
        var dir = Directory.CreateTempSubdirectory("lifepet-location-test");
        try
        {
            var path = Path.Combine(dir.FullName, "state.json");
            var data = new PersistedData();
            data.State.Location = PetLocation.Home;
            data.Settings.GameExecutablePath = "C:\\Games\\LifePetGame.exe";
            PetStore.Save(path, data);

            // The shared contract: location is a plain string in JSON so
            // the Godot game can read/write it without .NET.
            Assert.Contains("\"Location\": \"Home\"", File.ReadAllText(path));

            var loaded = PetStore.Load(path);
            Assert.Equal(PetLocation.Home, loaded.State.Location);
            Assert.Equal("C:\\Games\\LifePetGame.exe",
                loaded.Settings.GameExecutablePath);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
