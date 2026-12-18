using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace AgentAssistant;

public sealed class App : Application
{
    private Controller? _controller;

    public override void Initialize()
    {
        Name = "Agent Assistant";
        RequestedThemeVariant = ThemeVariant.Light;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnExplicitShutdown;
            var config = AppConfig.Load();
            L.LoadExternal();
            L.Apply(config.Language);
            _controller = new Controller(this, desktop, config);
            desktop.Exit += (_, _) => _controller.Dispose();
            _controller.Start();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
