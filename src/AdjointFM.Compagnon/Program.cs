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
        {
            // « AdjointFM.exe --apres-match » ouvre directement le débrief du dernier match.
            bool apres = bureau.Args?.Contains("--apres-match") == true;
            bureau.MainWindow = new FenetreAdjoint(ConfigurationCompagnon.Charger(), apres);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
