using CaptureTool.Application.Abstractions.Capture.Image.CaptureImage;
using CaptureTool.Application.Abstractions.Capture.Overlay.OpenCaptureOverlay;
using CaptureTool.Application.Abstractions.Edit.Image.OpenImageEditPage;
using CaptureTool.Application.Abstractions.Settings;
using CaptureTool.Application.Abstractions.Shutdown;
using CaptureTool.Application.Abstractions.Themes;
using CaptureTool.Application.Abstractions.Windowing.ShowMainWindow;
using CaptureTool.Domain.Capture;
using CaptureTool.Domain.FileSystem;
using CaptureTool.Presentation.Factories;
using CaptureTool.Presentation.ViewModels;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Drawing;

namespace CaptureTool.Presentation.Features.SelectionOverlay;

public sealed partial class SelectionOverlayWindowViewModel : LoadableViewModelBase<SelectionOverlayWindowOptions>
{
    private readonly IOpenCaptureOverlayUseCase _openVideoCaptureOverlayCommand;
    private readonly IOpenImageEditPageUseCase _openImageEditCommand;
    private readonly IShowMainWindowUseCase _showMainWindowCommand;
    private readonly ICaptureImageUseCase _captureImageCommand;
    private readonly IShutdownHandler _shutdownHandler;
    private readonly ISettingsService _settingsService;
    private bool _updatingSupportedCaptureTypes;
    private readonly IFactoryServiceWithArgs<CaptureTypeViewModel, CaptureType> _captureTypeViewModelFactory;

    private static readonly CaptureType[] _imageCaptureTypes = [
        CaptureType.Rectangle,
        CaptureType.Window,
        CaptureType.FullScreen,
        CaptureType.AllScreens,
    ];

    private static readonly CaptureType[] _videoCaptureTypes = [
        CaptureType.Rectangle,
        CaptureType.Window,
        CaptureType.FullScreen,
    ];

    public IAsyncRelayCommand RequestCaptureCommand { get; }
    public IAsyncRelayCommand CloseOverlayCommand { get; }
    public IRelayCommand<(int Index, SelectionUpdateSource Source)> UpdateSelectedCaptureModeCommand { get; }
    public IAsyncRelayCommand<(int Index, SelectionUpdateSource Source)> UpdateSelectedCaptureTypeCommand { get; }
    public IRelayCommand<SelectionOverlaySelection> UpdateSelectionCommand { get; }
    public IRelayCommand<CaptureOptions> UpdateCaptureOptionsCommand { get; }

    public event EventHandler<CaptureOptions>? CaptureOptionsUpdated;
    public event EventHandler<(int Index, SelectionUpdateSource Source)>? CaptureModeIndexChanged;
    public event EventHandler<(int Index, SelectionUpdateSource Source)>? CaptureTypeIndexChanged;

    public bool IsPrimary => Monitor?.IsPrimary ?? false;

    private ObservableCollection<CaptureTypeViewModel> _supportedCaptureTypes = [];

    public ObservableCollection<CaptureTypeViewModel> SupportedCaptureTypes
    {
        get => _supportedCaptureTypes;
        private set
        {
            _supportedCaptureTypes = value;
            RaisePropertyChanged(nameof(SupportedCaptureTypes));
        }
    }

    private int _selectedCaptureTypeIndex;

    public int SelectedCaptureTypeIndex
    {
        get => _selectedCaptureTypeIndex;
        private set => Set(ref _selectedCaptureTypeIndex, value);
    }

    public CaptureType? GetSelectedCaptureType()
        => SelectedCaptureTypeIndex != -1 && SelectedCaptureTypeIndex < SupportedCaptureTypes.Count
            ? SupportedCaptureTypes[SelectedCaptureTypeIndex].CaptureType
            : null;

    public bool UsesCrosshairCursor
    {
        get;
        private set => Set(ref field, value);
    }

    private ObservableCollection<CaptureModeViewModel> _supportedCaptureModes = [];

    public ObservableCollection<CaptureModeViewModel> SupportedCaptureModes
    {
        get => _supportedCaptureModes;
        private set
        {
            _supportedCaptureModes = value;
            RaisePropertyChanged(nameof(SupportedCaptureModes));
        }
    }

    private int _selectedCaptureModeIndex;

    public int SelectedCaptureModeIndex
    {
        get => _selectedCaptureModeIndex;
        private set => Set(ref _selectedCaptureModeIndex, value);
    }

    public CaptureMode? GetSelectedCaptureMode()
        => SelectedCaptureModeIndex != -1 && SelectedCaptureModeIndex < SupportedCaptureModes.Count
            ? SupportedCaptureModes[SelectedCaptureModeIndex].CaptureMode
            : null;

    public Rectangle CaptureArea
    {
        get;
        private set => Set(ref field, value);
    }

    public MonitorCaptureResult? Monitor
    {
        get;
        private set => Set(ref field, value);
    }

    public IList<WindowInfo> MonitorWindows
    {
        get;
        private set => Set(ref field, value);
    }

    public nint SelectedWindowHandle
    {
        get;
        private set => Set(ref field, value);
    }

    public AppTheme CurrentAppTheme
    {
        get;
        private set => Set(ref field, value);
    }

    public AppTheme DefaultAppTheme
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsDesktopAudioEnabled
    {
        get;
        private set => Set(ref field, value);
    }

    public bool IsCapturingVideo
    {
        get;
        private set => Set(ref field, value);
    }

    public SelectionOverlayWindowViewModel(
        IOpenImageEditPageUseCase openImageEditPageCommand,
        IOpenCaptureOverlayUseCase openVideoCaptureOverlayCommand,
        IShowMainWindowUseCase showMainWindowCommand,
        ICaptureImageUseCase captureImageCommand,
        IThemeService themeService,
        IShutdownHandler shutdownHandler,
        IFactoryServiceWithArgs<CaptureModeViewModel, CaptureMode> captureModeViewModelFactory,
        IFactoryServiceWithArgs<CaptureTypeViewModel, CaptureType> captureTypeViewModelFactory,
        ISettingsService settingsService)
    {
        _openImageEditCommand = openImageEditPageCommand;
        _openVideoCaptureOverlayCommand = openVideoCaptureOverlayCommand;
        _showMainWindowCommand = showMainWindowCommand;
        _captureImageCommand = captureImageCommand;
        _shutdownHandler = shutdownHandler;
        _settingsService = settingsService;
        _captureTypeViewModelFactory = captureTypeViewModelFactory;

        CaptureArea = Rectangle.Empty;
        MonitorWindows = [];

        DefaultAppTheme = themeService.DefaultTheme;
        CurrentAppTheme = themeService.CurrentTheme;

        RequestCaptureCommand = new AsyncRelayCommand(RequestCaptureAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        CloseOverlayCommand = new AsyncRelayCommand(CloseOverlayAsync, AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateSelectedCaptureModeCommand = new RelayCommand<(int Index, SelectionUpdateSource Source)>(UpdateSelectedCaptureMode);
        UpdateSelectedCaptureTypeCommand = new AsyncRelayCommand<(int Index, SelectionUpdateSource Source)>(UpdateSelectedCaptureTypeAsync,
            AsyncRelayCommandOptions.AllowConcurrentExecutions | AsyncRelayCommandOptions.FlowExceptionsToTaskScheduler);
        UpdateSelectionCommand = new RelayCommand<SelectionOverlaySelection>(UpdateSelection);
        UpdateCaptureOptionsCommand = new RelayCommand<CaptureOptions>(UpdateCaptureOptions);

        CaptureModeViewModel imageModeVM = captureModeViewModelFactory.Create(CaptureMode.Image);
        _supportedCaptureModes.Add(imageModeVM);

        CaptureModeViewModel videoModeVM = captureModeViewModelFactory.Create(CaptureMode.Video);
        _supportedCaptureModes.Add(videoModeVM);

        IsDesktopAudioEnabled = true;
    }

    public override void Load(SelectionOverlayWindowOptions options)
    {
        ThrowIfNotReadyToLoad();
        StartLoading();

        Monitor = options.Monitor;
        MonitorWindows = [.. options.MonitorWindows];

        var targetMode = SupportedCaptureModes.First(vm => vm.CaptureMode == options.CaptureOptions.CaptureMode);
        UpdateSelectedCaptureMode((_supportedCaptureModes.IndexOf(targetMode), SelectionUpdateSource.Programmatic));

        SelectDefaultCaptureType();

        base.Load(options);
    }

    private async Task CloseOverlayAsync()
    {
        try
        {
            var response = await _showMainWindowCommand.ExecuteAsync(
                new ShowMainWindowRequest(CreateIfUnavailable: false),
                CancellationToken.None);

            if (response.Value?.Succeeded != true)
            {
                _shutdownHandler.Shutdown();
            }
        }
        catch (Exception)
        {
            _shutdownHandler.Shutdown();
        }
    }

    private void UpdateSelection(SelectionOverlaySelection selection)
    {
        SelectedWindowHandle = selection.Area.IsEmpty ? 0 : selection.WindowHandle;
        CaptureArea = selection.Area;
    }

    private void UpdateCaptureOptions(CaptureOptions options)
    {
        var targetMode = SupportedCaptureModes.First(vm => vm.CaptureMode == options.CaptureMode);
        UpdateSelectedCaptureMode((_supportedCaptureModes.IndexOf(targetMode), SelectionUpdateSource.Programmatic));

        SelectDefaultCaptureType();

        UpdateSelection(SelectionOverlaySelection.Empty);

        CaptureOptionsUpdated?.Invoke(this, new CaptureOptions(options.CaptureMode, GetSelectedCaptureType() ?? CaptureType.Rectangle));
    }

    private void UpdateSelectedCaptureMode((int Index, SelectionUpdateSource Source) args)
    {
        if (args.Index < 0 || args.Index >= SupportedCaptureModes.Count || _updatingSupportedCaptureTypes)
        {
            return;
        }

        if (args.Index == SelectedCaptureModeIndex && SupportedCaptureTypes.Count > 0)
        {
            return;
        }

        CaptureType? previousType = GetSelectedCaptureType();
        SelectedCaptureModeIndex = args.Index;
        UpdateSupportedCaptureTypes(previousType);

        // Raise event with source information for propagation control
        CaptureModeIndexChanged?.Invoke(this, args);
    }

    private async Task UpdateSelectedCaptureTypeAsync((int Index, SelectionUpdateSource Source) args)
    {
        if (_updatingSupportedCaptureTypes || args.Index < 0 || args.Index >= SupportedCaptureTypes.Count || args.Index == SelectedCaptureTypeIndex)
        {
            return;
        }

        SelectedCaptureTypeIndex = args.Index;
        UpdateUsesCrosshairCursor();

        // Raise event with source information for propagation control
        CaptureTypeIndexChanged?.Invoke(this, args);

        if (args.Source == SelectionUpdateSource.UserInteraction &&
            CaptureTypeSettingValues.Parse(_settingsService.Get(CaptureToolSettings.Settings_Capture_DefaultType)) is null &&
            GetSelectedCaptureType() is { } captureType &&
            CaptureTypeSettingValues.Serialize(captureType) is { } value)
        {
            await _settingsService.TrySetAndSaveAsync(CaptureToolSettings.Settings_Capture_LastType, value, CancellationToken.None);
        }
    }

    private void UpdateSupportedCaptureTypes(CaptureType? previousType)
    {
        _updatingSupportedCaptureTypes = true;
        try
        {
            _supportedCaptureTypes.Clear();
            if (SupportedCaptureModes.Count == 0)
            {
                SelectedCaptureTypeIndex = -1;
                UpdateUsesCrosshairCursor();
                return;
            }

            var supportedCaptureTypes = GetSelectedCaptureMode() switch
            {
                CaptureMode.Image => _imageCaptureTypes,
                CaptureMode.Video => _videoCaptureTypes,
                _ => []
            };

            foreach (var supportedCaptureType in supportedCaptureTypes)
            {
                _supportedCaptureTypes.Add(_captureTypeViewModelFactory.Create(supportedCaptureType));
            }

            CaptureType defaultCaptureType = previousType is { } type && CaptureTypeSettingValues.Serialize(type) is not null
                ? type
                : GetDefaultCaptureType();
            int defaultCaptureTypeIndex = SupportedCaptureTypes
                .Select((vm, index) => (vm.CaptureType, Index: index))
                .FirstOrDefault(item => item.CaptureType == defaultCaptureType).Index;

            SelectedCaptureTypeIndex = defaultCaptureTypeIndex;
            // Clearing ItemsSource clears the ComboBox selection even when the
            // selected index is unchanged between image and video capture.
            RaisePropertyChanged(nameof(SelectedCaptureTypeIndex));
            UpdateUsesCrosshairCursor();
            CaptureTypeIndexChanged?.Invoke(this, (defaultCaptureTypeIndex, SelectionUpdateSource.Programmatic));
        }
        finally
        {
            _updatingSupportedCaptureTypes = false;
        }
    }

    private void UpdateUsesCrosshairCursor()
    {
        UsesCrosshairCursor = GetSelectedCaptureType() == CaptureType.Rectangle;
    }

    private CaptureType GetDefaultCaptureType()
        => CaptureTypeSettingValues.Resolve(
            _settingsService.Get(CaptureToolSettings.Settings_Capture_DefaultType),
            _settingsService.Get(CaptureToolSettings.Settings_Capture_LastType));

    private void SelectDefaultCaptureType()
    {
        CaptureType captureType = GetDefaultCaptureType();
        SelectedCaptureTypeIndex = SupportedCaptureTypes.ToList().FindIndex(vm => vm.CaptureType == captureType);
        UpdateUsesCrosshairCursor();
        CaptureTypeIndexChanged?.Invoke(this, (SelectedCaptureTypeIndex, SelectionUpdateSource.Programmatic));
    }

    private async Task RequestCaptureAsync()
    {
        if (Monitor == null || CaptureArea == Rectangle.Empty)
        {
            return;
        }

        if (SupportedCaptureModes[SelectedCaptureModeIndex].CaptureMode == CaptureMode.Image)
        {
            NewCaptureArgs args = new(Monitor.Value, CaptureArea);
            ImageFile? image = (await _captureImageCommand.ExecuteAsync(new CaptureImageRequest(args), CancellationToken.None)).Value?.Image;
            if (image != null)
            {
                await _openImageEditCommand.ExecuteAsync(new OpenImageEditPageRequest(image), CancellationToken.None);
            }
        }
        else if (SupportedCaptureModes[SelectedCaptureModeIndex].CaptureMode == CaptureMode.Video)
        {
            CaptureType captureType = GetSelectedCaptureType() ?? CaptureType.FullScreen;
            nint windowHandle = captureType == CaptureType.Window ? SelectedWindowHandle : 0;
            NewCaptureArgs args = new(Monitor.Value, CaptureArea, captureType, windowHandle);
            await _openVideoCaptureOverlayCommand.ExecuteAsync(new OpenCaptureOverlayRequest(args), CancellationToken.None);
        }
    }

    public override void Dispose()
    {
        // Explicitly null Monitor to release the ~100MB PixelBuffer reference
        Monitor = null;
        MonitorWindows = [];
        SelectedWindowHandle = 0;

        // Clear collections to release any remaining references
        _supportedCaptureTypes.Clear();
        _supportedCaptureModes.Clear();

        base.Dispose();
    }
}
