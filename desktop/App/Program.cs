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
            var controller = new DesktopController(a => Dispatcher.UIThread.Post(a));
            var window = new MainWindow(english, controller);
            lifetime.MainWindow = window;
            if (args.Contains("--smoke-test"))
            {
                // Exercise the unpacked native GUI and Linux helper with a fixed
                // offline sample. Never start a session, enumerate Zoom or open a device.
                window.Opened += async (_, _) =>
                {
                    await Task.Delay(400);
                    if (!window.IsVisible || controller.English != english ||
                        controller.Snapshot.State != RunState.Idle || controller.Voice != VoiceMode.Off)
                        throw new InvalidOperationException("Unexpected startup state.");
                    if (OperatingSystem.IsLinux())
                    {
                        using var helper = new NativeAudio("test", english ? "en" : "ru");
                        var sample = await helper.Sample(CancellationToken.None);
                        if (Audio.Peak(sample) == 0) throw new InvalidDataException("Silent test speech.");
                    }
                    Console.WriteLine(english ? "OK English startup" : "OK Russian startup");
                    window.Close();
                };
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<DesktopApp>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
}
