using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AdjointFM.Compagnon;

public static class Program
{
    [STAThread]
    public static void Main(string[] args) => ConstruireApplication().StartWithClassicDesktopLifetime(args);

    public static AppBuilder ConstruireApplication() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime bureau)
            bureau.MainWindow = new FenetreAdjoint(ConfigurationCompagnon.Charger());
        base.OnFrameworkInitializationCompleted();
    }
}
