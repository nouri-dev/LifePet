using System.Threading;
using System.Windows;
using LifePet.App.Services;
using LifePet.App.ViewModels;
using LifePet.App.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LifePet.App;

/// <summary>
/// Composition root: dependency injection, single-instance guard, startup.
/// </summary>
public partial class App : Application
{
    private Mutex? _singleInstance;
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true,
            "LifePet.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddDebug());
        services.AddSingleton<ILocalizationService, LocalizationService>();
        services.AddSingleton<ISoundService, SoundService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<IActiveWindowProbe, ActiveWindowProbe>();
        services.AddSingleton<ProjectWatcherService>();
        services.AddSingleton<IPetService, PetService>();
        services.AddSingleton<HotkeyService>();
        services.AddSingleton<PetViewModel>();
        services.AddSingleton<PetWindow>();
        _services = services.BuildServiceProvider();

        var pet = _services.GetRequiredService<IPetService>();
        var window = _services.GetRequiredService<PetWindow>();
        MainWindow = window;
        window.Show();
        pet.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _services?.GetService<IPetService>()?.Save(); } catch { /* shutting down */ }
        _services?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
