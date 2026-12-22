using CaptureTool.Application.Abstractions.Activation;
using CaptureTool.Application.Abstractions.Logging;
using CaptureTool.Application.Abstractions.Themes;
using CaptureTool.Presentation.Activation;
using CaptureTool.Presentation.Windows.WinUI.Activation;
using CaptureTool.Presentation.Windows.WinUI.UiTests;
using CaptureTool.Presentation.Windows.WinUI.Xaml.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace CaptureTool.Presentation.Windows.WinUI;

public partial class App : Microsoft.UI.Xaml.Application
{
    internal new static App Current => (App)Microsoft.UI.Xaml.Application.Current;

    private readonly StartupActivationQueue<ActivationMaterializationResult> _redirectedActivations;

    internal AppServiceProvider ServiceProvider { get; }
    internal DispatcherQueue DispatcherQueue { get; }

    public App() : this(new StartupActivationQueue<ActivationMaterializationResult>())
    {
    }

    internal App(StartupActivationQueue<ActivationMaterializationResult> redirectedActivations)
    {
        if (UiTestLaunchOptions.Current.IsEnabled && UiTestLaunchOptions.Current.Language is { Length: > 0 } language)
        {
            // Unpackaged UI test launches use a process-local resource override.
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language;
        }
        _redirectedActivations = redirectedActivations;
        UnhandledException += App_UnhandledException;
        DispatcherQueue = DispatcherQueue.GetForCurrentThread();
        ServiceProvider = new();
        InitializeComponent();
        RestoreAppTheme();
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        ServiceProvider.GetService<ILogService>().LogException(e.Exception,
            $"Unhandled exception occurred. HRESULT: 0x{e.Exception.HResult:X8}. XAML message: {e.Message}");
    }

    internal Task PrepareForShutdownAsync() =>
        ServiceProvider.GetService<AppNavigationHandler>().PrepareForShutdownAsync();

    private void RestoreAppTheme()
    {
        IThemeService themeService = ServiceProvider.GetService<IThemeService>();

        AppTheme defaultTheme = RequestedTheme == ApplicationTheme.Light ? AppTheme.Light : AppTheme.Dark;
        themeService.Initialize(defaultTheme);
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs launchArgs)
    {
        if (UiTestLaunchOptions.Current.IsEnabled)
        {
            IActivationHandler activationHandler = ServiceProvider.GetService<IActivationHandler>();
            if (UiTestLaunchOptions.ProtocolUri is { } protocolUri)
                await activationHandler.HandleProtocolActivationAsync(new Uri(protocolUri));
            else
                await LaunchMainWindowAsync(activationHandler);
            return;
        }

        AppActivationArguments args = AppInstance.GetCurrent().GetActivatedEventArgs();
        await HandleMaterializedActivationAsync(ActivationMaterializer.Materialize(args));
        _redirectedActivations.Attach(Activate);
    }

    private Task LaunchMainWindowAsync(IActivationHandler activationHandler)
    {
        // Create the WinUI root before startup yields. If the first window is created
        // during Live Visual Tree attachment, WinUI can fail fast removing it on exit.
        // The host loads its localized content after startup. Protocol launches stay lazy.
        _ = ServiceProvider.GetService<MainWindow>();
        return activationHandler.HandleLaunchActivationAsync();
    }

    internal void Activate(ActivationMaterializationResult activation)
    {
        bool enqueued = DispatcherQueue.TryEnqueue(async () =>
        {
            await HandleMaterializedActivationAsync(activation);
        });

        if (!enqueued)
        {
            ServiceProvider.GetService<ILogService>().LogWarning("Failed to enqueue activation on the UI thread.");
        }
    }

    private async Task HandleMaterializedActivationAsync(ActivationMaterializationResult result)
    {
        if (result.Activation is MaterializedActivation activation)
        {
            await ActivateAsync(activation);
            return;
        }

        string message = result.FailureMessage ?? "Activation data is unavailable.";
        if (result.FailureException is Exception exception)
        {
            ServiceProvider.GetService<ILogService>().LogException(exception, message);
        }
        else
        {
            ServiceProvider.GetService<ILogService>().LogWarning(message);
        }
    }

    private async Task ActivateAsync(MaterializedActivation activation)
    {
        IActivationHandler activationHandler = ServiceProvider.GetService<IActivationHandler>();
        try
        {
            switch (activation.Kind)
            {
                case ExtendedActivationKind.Launch:
                    await LaunchMainWindowAsync(activationHandler);
                    break;

                case ExtendedActivationKind.Protocol:
                    if (activation.ProtocolUri is not null)
                    {
                        await activationHandler.HandleProtocolActivationAsync(activation.ProtocolUri);
                    }
                    else
                    {
                        ServiceProvider.GetService<ILogService>().LogWarning("Protocol activation URI is unavailable.");
                    }
                    break;

                default:
                    ServiceProvider.GetService<ILogService>().LogWarning("Unexpected activation kind.");
                    break;
            }
        }
        catch (Exception e)
        {
            ServiceProvider.GetService<ILogService>().LogException(e, "Activation failed.");
        }
    }
}
