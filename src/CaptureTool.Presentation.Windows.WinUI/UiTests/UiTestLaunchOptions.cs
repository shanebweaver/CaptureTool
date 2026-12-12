using CaptureTool.Application.Abstractions.Themes;

namespace CaptureTool.Presentation.Windows.WinUI.UiTests;

internal sealed class UiTestLaunchOptions
{
    public const string DefaultInstanceKey = "MySingleInstanceApp";

    private UiTestLaunchOptions(
        bool isEnabled,
        string? imageFilePath,
        string? dataFolderPath,
        string? temporaryFolderPath,
        string? language = null)
    {
        IsEnabled = isEnabled;
        ImageFilePath = imageFilePath;
        DataFolderPath = dataFolderPath;
        TemporaryFolderPath = temporaryFolderPath;
        Language = language;
    }

    public static UiTestLaunchOptions Current { get; private set; } = new(
        false,
        null,
        null,
        null);

    public bool IsEnabled { get; }

    public string? ImageFilePath { get; }

    public string? DataFolderPath { get; }

    public string? TemporaryFolderPath { get; }

    public string? Language { get; }

    public static bool DetailsFixture { get; private set; }
    public static bool MediaTabs { get; private set; }
    public static bool CaptureFixture { get; private set; }
    public static string? LiveAudioFixture { get; private set; }
    public static bool Onboarding { get; private set; }
    public static string? AiProfile { get; private set; }
    public static string? TextFixturePath { get; private set; }
    public static string? ProtocolUri { get; private set; }
    public static bool ScreenshotMode { get; private set; }
    public static string? ScreenshotScene { get; private set; }
    public static AppTheme ScreenshotTheme { get; private set; }

    public static void Initialize(string[] args)
    {
        ScreenshotMode = args.Contains("--capturetool-screenshots", StringComparer.OrdinalIgnoreCase);
        ScreenshotScene = ScreenshotMode ? GetOptionValue(args, "--screenshot-scene") : null;
        ScreenshotTheme = AppTheme.SystemDefault;
        if (ScreenshotMode)
        {
            if (ScreenshotScene is not ("home" or "crop" or "edit"))
                throw new ArgumentException("Screenshot scene must be home, crop, or edit.");
            ScreenshotTheme = GetOptionValue(args, "--screenshot-theme") switch
            {
                "light" => AppTheme.Light,
                "dark" => AppTheme.Dark,
                _ => throw new ArgumentException("Screenshot theme must be light or dark."),
            };
        }
        bool isEnabled = ScreenshotMode || args.Contains("--capturetool-ui-test", StringComparer.OrdinalIgnoreCase);
        ProtocolUri = isEnabled ? GetOptionValue(args, "--ui-test-protocol") : null;
        AiProfile = isEnabled ? GetOptionValue(args, "--ui-test-ai-profile") : null;
        Onboarding = isEnabled && args.Contains("--ui-test-onboarding", StringComparer.OrdinalIgnoreCase);
        TextFixturePath = isEnabled ? GetOptionValue(args, "--ui-test-text-fixture") : null;
        DetailsFixture = isEnabled && args.Contains("--ui-test-details", StringComparer.OrdinalIgnoreCase);
        MediaTabs = isEnabled && args.Contains("--ui-test-media-tabs", StringComparer.OrdinalIgnoreCase);
        CaptureFixture = DetailsFixture && args.Contains("--ui-test-capture", StringComparer.OrdinalIgnoreCase);
        LiveAudioFixture = isEnabled ? GetOptionValue(args, "--ui-test-live-audio") : null;

        Current = new(
            isEnabled,
            GetOptionValue(args, "--ui-test-image"),
            GetOptionValue(args, "--ui-test-data-dir"),
            GetOptionValue(args, "--ui-test-temp-dir"),
            GetOptionValue(args, "--ui-test-language"));
    }

    private static string? GetOptionValue(string[] args, string optionName)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], optionName, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
