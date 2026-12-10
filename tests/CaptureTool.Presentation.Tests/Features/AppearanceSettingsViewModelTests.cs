using CaptureTool.Application.Abstractions.Localization;
using CaptureTool.Application.Abstractions.Settings.RestartSettingsApplication;
using CaptureTool.Application.Abstractions.Settings.UpdateAppLanguage;
using CaptureTool.Application.Abstractions.Settings.UpdateAppTheme;
using CaptureTool.Application.Abstractions.Themes;
using CaptureTool.Application.Abstractions.UseCases;
using CaptureTool.Presentation.Factories;
using CaptureTool.Presentation.Features.Settings;
using Moq;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AppearanceSettingsViewModelTests
{
    [TestMethod]
    public void Refresh_AfterResetUpdatesSelectionsAndRestartNoticesWithoutReplacingOptions()
    {
        using var fixture = new Fixture();
        fixture.ViewModel.Refresh();
        var languages = fixture.ViewModel.AppLanguages.ToArray();
        var themes = fixture.ViewModel.AppThemes.ToArray();
        Assert.AreEqual(0, fixture.ViewModel.SelectedAppLanguageIndex);
        Assert.AreEqual(1, fixture.ViewModel.SelectedAppThemeIndex);
        Assert.IsTrue(fixture.ViewModel.ShowAppLanguageRestartMessage);
        Assert.IsTrue(fixture.ViewModel.ShowAppThemeRestartMessage);

        fixture.LanguageOverride = null;
        fixture.CurrentTheme = AppTheme.SystemDefault;
        fixture.ViewModel.Refresh();
        fixture.ViewModel.Refresh();

        Assert.AreEqual(1, fixture.ViewModel.SelectedAppLanguageIndex);
        Assert.AreEqual(2, fixture.ViewModel.SelectedAppThemeIndex);
        Assert.IsFalse(fixture.ViewModel.ShowAppLanguageRestartMessage);
        Assert.IsFalse(fixture.ViewModel.ShowAppThemeRestartMessage);
        CollectionAssert.AreEqual(languages, fixture.ViewModel.AppLanguages.ToArray());
        CollectionAssert.AreEqual(themes, fixture.ViewModel.AppThemes.ToArray());
        fixture.LanguageAction.VerifyNoOtherCalls();
        fixture.ThemeAction.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task FailedAppearanceChanges_RestoreCommittedSelections()
    {
        using var fixture = new Fixture();
        fixture.ViewModel.Refresh();
        fixture.LanguageAction.Setup(action => action.ExecuteAsync(new UpdateAppLanguageRequest(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<UpdateAppLanguageResponse>.Success(new(false)));
        fixture.ThemeAction.Setup(action => action.ExecuteAsync(new UpdateAppThemeRequest(0), It.IsAny<CancellationToken>()))
            .ReturnsAsync(UseCaseResponse<UpdateAppThemeResponse>.Failure());

        await fixture.ViewModel.UpdateAppLanguageCommand.ExecuteAsync(1);
        await fixture.ViewModel.UpdateAppThemeCommand.ExecuteAsync(0);

        Assert.AreEqual(0, fixture.ViewModel.SelectedAppLanguageIndex);
        Assert.AreEqual(1, fixture.ViewModel.SelectedAppThemeIndex);
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(100)]
    public async Task TransientOrInvalidSelections_DoNotInvokeSettingsChanges(int index)
    {
        using var fixture = new Fixture();
        fixture.ViewModel.Refresh();

        await fixture.ViewModel.UpdateAppLanguageCommand.ExecuteAsync(index);
        await fixture.ViewModel.UpdateAppThemeCommand.ExecuteAsync(index);

        Assert.AreEqual(0, fixture.ViewModel.SelectedAppLanguageIndex);
        Assert.AreEqual(1, fixture.ViewModel.SelectedAppThemeIndex);
        fixture.LanguageAction.VerifyNoOtherCalls();
        fixture.ThemeAction.VerifyNoOtherCalls();
    }

    private sealed class Fixture : IDisposable
    {
        public Mock<IUpdateAppLanguageUseCase> LanguageAction { get; } = new();
        public Mock<IUpdateAppThemeUseCase> ThemeAction { get; } = new();
        public IAppLanguage? LanguageOverride { get; set; } = Mock.Of<IAppLanguage>(language => language.Value == "de-DE");
        public AppTheme CurrentTheme { get; set; } = AppTheme.Dark;
        public AppearanceSettingsViewModel ViewModel { get; }

        public Fixture()
        {
            var startupLanguage = Mock.Of<IAppLanguage>(language => language.Value == "en-US");
            var localization = new Mock<ILocalizationService>();
            localization.SetupGet(service => service.SupportedLanguages).Returns([LanguageOverride!]);
            localization.SetupGet(service => service.LanguageOverride).Returns(() => LanguageOverride);
            localization.SetupGet(service => service.RequestedLanguage).Returns(() => LanguageOverride ?? startupLanguage);
            localization.SetupGet(service => service.StartupLanguage).Returns(startupLanguage);
            localization.SetupGet(service => service.DefaultLanguage).Returns(startupLanguage);
            localization.Setup(service => service.GetString(It.IsAny<string>())).Returns<string>(key => key);
            var themes = new Mock<IThemeService>();
            themes.SetupGet(service => service.CurrentTheme).Returns(() => CurrentTheme);
            themes.SetupGet(service => service.StartupTheme).Returns(AppTheme.Light);
            themes.SetupGet(service => service.DefaultTheme).Returns(AppTheme.Light);
            var languageFactory = new Mock<IFactoryServiceWithArgs<AppLanguageViewModel, IAppLanguage?>>();
            languageFactory.Setup(factory => factory.Create(It.IsAny<IAppLanguage?>()))
                .Returns<IAppLanguage?>(language => new(language, localization.Object));
            var themeFactory = new Mock<IFactoryServiceWithArgs<AppThemeViewModel, AppTheme>>();
            themeFactory.Setup(factory => factory.Create(It.IsAny<AppTheme>()))
                .Returns<AppTheme>(theme => new(theme, localization.Object));
            ViewModel = new(Mock.Of<IRestartSettingsApplicationUseCase>(), LanguageAction.Object, ThemeAction.Object,
                localization.Object, themes.Object, languageFactory.Object, themeFactory.Object);
        }

        public void Dispose() => ViewModel.Dispose();
    }
}
