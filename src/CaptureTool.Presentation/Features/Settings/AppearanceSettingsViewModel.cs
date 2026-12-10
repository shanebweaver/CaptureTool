using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Settings.RestartSettingsApplication;
using CaptureTool.Application.Abstractions.Settings.UpdateAppLanguage;
using CaptureTool.Application.Abstractions.Settings.UpdateAppTheme;
using CaptureTool.Application.Abstractions.Themes;
using CaptureTool.Presentation.Factories;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace CaptureTool.Presentation.Features.Settings;

public sealed class AppearanceSettingsViewModel : SettingsSectionViewModel
{
    private readonly IRestartSettingsApplicationUseCase _restartAppAction;
    private readonly IUpdateAppLanguageUseCase _updateAppLanguageAction;
    private readonly IUpdateAppThemeUseCase _updateAppThemeAction;
    private readonly ILocalizationService _localizationService;
    private readonly IThemeService _themeService;
    private readonly IFactoryServiceWithArgs<AppLanguageViewModel, IAppLanguage?> _appLanguageViewModelFactory;
    private readonly IFactoryServiceWithArgs<AppThemeViewModel, AppTheme> _appThemeViewModelFactory;
    private readonly AppTheme[] SupportedAppThemes = [
        AppTheme.Light,
        AppTheme.Dark,
        AppTheme.SystemDefault,
    ];

    public ObservableCollection<AppLanguageViewModel> AppLanguages
    {
        get;
        private set => Set(ref field, value);
    }

    public int SelectedAppLanguageIndex
    {
        get;
        private set => Set(ref field, value);
    }

    public bool ShowAppLanguageRestartMessage
    {
        get;
        private set => Set(ref field, value);
    }

    public ObservableCollection<AppThemeViewModel> AppThemes
    {
        get;
        private set => Set(ref field, value);
    }

    public int SelectedAppThemeIndex
    {
        get;
        private set => Set(ref field, value);
    }

    public bool ShowAppThemeRestartMessage
    {
        get;
        private set => Set(ref field, value);
    }

    public IAsyncRelayCommand<int> UpdateAppLanguageCommand { get; }
    public IAsyncRelayCommand<int> UpdateAppThemeCommand { get; }
    public IAsyncRelayCommand RestartAppCommand { get; }

    public AppearanceSettingsViewModel(
        IRestartSettingsApplicationUseCase restartAppAction,
        IUpdateAppLanguageUseCase updateAppLanguageAction,
        IUpdateAppThemeUseCase updateAppThemeAction,
        ILocalizationService localizationService,
        IThemeService themeService,
        IFactoryServiceWithArgs<AppLanguageViewModel, IAppLanguage?> appLanguageViewModelFactory,
        IFactoryServiceWithArgs<AppThemeViewModel, AppTheme> appThemeViewModelFactory)
    {
        _restartAppAction = restartAppAction;
        _updateAppLanguageAction = updateAppLanguageAction;
        _updateAppThemeAction = updateAppThemeAction;
        _localizationService = localizationService;
        _themeService = themeService;
        _appLanguageViewModelFactory = appLanguageViewModelFactory;
        _appThemeViewModelFactory = appThemeViewModelFactory;
        AppThemes = new(SupportedAppThemes.Select(_appThemeViewModelFactory.Create));
        AppLanguages = new(_localizationService.SupportedLanguages.Select(language => _appLanguageViewModelFactory.Create(language)));
        AppLanguages.Add(_appLanguageViewModelFactory.Create(null)); // System default is always last.
        RestartAppCommand = new AsyncRelayCommand(RestartAppAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateAppLanguageCommand = new AsyncRelayCommand<int>(UpdateAppLanguageAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateAppThemeCommand = new AsyncRelayCommand<int>(UpdateAppThemeAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
    }

    protected override void RefreshCore()
    {
        SelectedAppLanguageIndex = GetCommittedAppLanguageIndex();
        int themeIndex = Array.IndexOf(SupportedAppThemes, _themeService.CurrentTheme);
        SelectedAppThemeIndex = themeIndex >= 0 ? themeIndex : Array.IndexOf(SupportedAppThemes, AppTheme.SystemDefault);
        UpdateShowAppLanguageRestartMessage();
        UpdateShowAppThemeRestartMessage();
    }

    private async Task UpdateAppLanguageAsync(int index)
    {
        if (index < 0 || index >= AppLanguages.Count || index == SelectedAppLanguageIndex)
        {
            return;
        }

        SelectedAppLanguageIndex = index;

        AppLanguageViewModel vm = AppLanguages[SelectedAppLanguageIndex];
        if (vm.Language == _localizationService.LanguageOverride)
        {
            return;
        }

        var response = await _updateAppLanguageAction.ExecuteAsync(
            new UpdateAppLanguageRequest(index),
            CancellationToken.None);
        if (response.Value?.Succeeded != true)
        {
            SelectedAppLanguageIndex = GetCommittedAppLanguageIndex();
        }

        UpdateShowAppLanguageRestartMessage();
    }

    private int GetCommittedAppLanguageIndex()
    {
        string? languageOverride = _localizationService.LanguageOverride?.Value;
        for (var index = 0; index < AppLanguages.Count - 1; index++)
        {
            if (AppLanguages[index].Language?.Value == languageOverride)
            {
                return index;
            }
        }

        return AppLanguages.Count - 1;
    }

    private void UpdateShowAppLanguageRestartMessage()
    {
        ShowAppLanguageRestartMessage =
            _localizationService.RequestedLanguage != _localizationService.StartupLanguage ||
            (_localizationService.LanguageOverride == null && _localizationService.StartupLanguage != _localizationService.DefaultLanguage);
    }

    private async Task UpdateAppThemeAsync(int index)
    {
        if (index < 0 || index >= AppThemes.Count || index == SelectedAppThemeIndex)
        {
            return;
        }

        SelectedAppThemeIndex = index;

        await _updateAppThemeAction.ExecuteAsync(new UpdateAppThemeRequest(index), CancellationToken.None);
        SelectedAppThemeIndex = Math.Max(0, Array.IndexOf(SupportedAppThemes, _themeService.CurrentTheme));
        UpdateShowAppThemeRestartMessage();
    }

    private void UpdateShowAppThemeRestartMessage()
    {
        var defaultTheme = _themeService.DefaultTheme;
        var startupTheme = _themeService.StartupTheme;
        var currentTheme = _themeService.CurrentTheme;

        // Make sure currentTheme is light or dark.
        // defaultTheme is never "SystemDefault".
        if (currentTheme == AppTheme.SystemDefault)
        {
            currentTheme = defaultTheme;
        }

        if (startupTheme == AppTheme.SystemDefault)
        {
            startupTheme = defaultTheme;
        }

        ShowAppThemeRestartMessage = currentTheme != startupTheme;
    }

    private async Task RestartAppAsync()
    {
        await _restartAppAction.ExecuteAsync(new RestartSettingsApplicationRequest(), CancellationToken.None);
    }
}
