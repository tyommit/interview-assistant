using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using System.Globalization;

namespace Interview;

internal sealed class DesktopApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            var args = lifetime.Args ?? [];
            var english = args.Contains("--en") || (!args.Contains("--ru") &&
                CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ru");
            lifetime.MainWindow = new MainWindow(english, new DesktopController(a => Dispatcher.UIThread.Post(a)));
        }
        base.OnFrameworkInitializationCompleted();
    }

    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<DesktopApp>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
}
