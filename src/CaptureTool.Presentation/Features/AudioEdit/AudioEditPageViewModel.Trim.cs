using CaptureTool.Domain.Audio;
using CaptureTool.Domain.Capture;
using CaptureTool.Presentation.Features.Audio;
using CommunityToolkit.Mvvm.Input;
using System.ComponentModel;

namespace CaptureTool.Presentation.Features.AudioEdit;

public sealed partial class AudioEditPageViewModel
{
    private static readonly TimeSpan MinimumSelection = TimeSpan.FromMilliseconds(10);
    private AudioTrimRange? _savedTrim;
    private bool _needsTrimReset;

    public string EditSessionName => "audio edit session";
    public bool HasUnsavedChanges => _needsTrimReset || Trim != _savedTrim;
    public IRelayCommand ToggleTrimModeCommand { get; }
    public IRelayCommand ResetTrimCommand { get; }
    public bool CanTrim => CanSave && AudioDuration > MinimumSelection;
    // Details can close the toolbar while an unrepresentable selection still needs Reset.
    public bool CanToggleTrimMode => CanTrim || (_needsTrimReset && IsMediaReady && !IsSaving);
    public bool IsInTrimMode { get; private set => Set(ref field, value); }
    public TimeSpan AudioDuration { get; private set; }
    public AudioTrimRange? Trim { get; private set; }
    public TimeSpan TrimStart => Trim?.Start ?? TimeSpan.Zero;
    public TimeSpan TrimEnd => Trim?.End ?? AudioDuration;
    public double TrimStartSeconds => TrimStart.TotalSeconds;
    public double TrimEndSeconds => TrimEnd.TotalSeconds;

    public void UpdateTrimStart(TimeSpan position)
    {
        if (!CanTrim) return;
        TimeSpan start = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, (TrimEnd - MinimumSelection).Ticks));
        SetTrim(new(start, TrimEnd));
    }

    public void UpdateTrimEnd(TimeSpan position)
    {
        if (!CanTrim) return;
        TimeSpan end = TimeSpan.FromTicks(Math.Clamp(position.Ticks, (TrimStart + MinimumSelection).Ticks, AudioDuration.Ticks));
        SetTrim(new(TrimStart, end));
    }

    // Some MP3 headers include more padding than the decoder returns. Only a
    // complete decode can narrow the duration confirmed by the player.
    private TimeSpan? GetPlayableDuration(TimeSpan? duration)
        => Waveform.DecodedDuration is { } decoded && decoded < duration &&
            AudioFileFormats.FromExtension(Path.GetExtension(AudioPath)) == AudioFileFormat.Mp3
            ? decoded : duration;

    private void Waveform_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AudioWaveformSessionViewModel.DecodedDuration) || !IsMediaReady ||
            GetPlayableDuration(AudioDuration) is not { } duration || duration == AudioDuration) return;

        SetDuration(duration, correctingPadding: true);
        var state = Waveform.State;
        Waveform.ReportMedia(state.SourceId, duration, state.Position, state.MediaState);
    }

    private void SetDuration(TimeSpan duration, bool correctingPadding = false)
    {
        var previousEnd = AudioDuration;
        AudioDuration = duration;
        // A rename or resume opens a fresh waveform for the same recording.
        if (Trim is { } trim && trim.End > duration)
        {
            var length = trim.End - trim.Start;
            if (correctingPadding && trim.End == previousEnd && length < duration)
                SetTrim(new(duration - length, duration));
            else if (duration - trim.Start >= MinimumSelection && trim.Start > TimeSpan.Zero)
                SetTrim(new(trim.Start, duration));
            else
            {
                // Never turn an unrepresentable edit into permission to copy the entire MP3.
                _needsTrimReset = correctingPadding;
                SetTrim(null);
                if (_needsTrimReset) IsInTrimMode = true;
            }
        }
        if (duration <= MinimumSelection && !_needsTrimReset) IsInTrimMode = false;
        Waveform.SetTrim(Trim);
        RaisePropertyChanged(nameof(AudioDuration));
        RaisePropertyChanged(nameof(TrimEnd));
        RaisePropertyChanged(nameof(TrimEndSeconds));
        UpdateSaveCommands();
    }

    private void ResetTrim()
    {
        _needsTrimReset = false;
        SetTrim(null);
        if (AudioDuration <= MinimumSelection) IsInTrimMode = false;
        RaisePropertyChanged(nameof(HasUnsavedChanges));
        UpdateSaveCommands();
    }

    private void SetTrim(AudioTrimRange? range)
    {
        // The original full range uses the lossless, byte-for-byte copy path.
        if (range?.Start == TimeSpan.Zero && range.End == AudioDuration) range = null;
        if (range == Trim) return;
        EditRevision++;
        Trim = range;
        Waveform.SetTrim(range);
        RaisePropertyChanged(nameof(Trim));
        RaisePropertyChanged(nameof(TrimStart));
        RaisePropertyChanged(nameof(TrimEnd));
        RaisePropertyChanged(nameof(TrimStartSeconds));
        RaisePropertyChanged(nameof(TrimEndSeconds));
        RaisePropertyChanged(nameof(HasUnsavedChanges));
        ResetTrimCommand.NotifyCanExecuteChanged();
    }
}
