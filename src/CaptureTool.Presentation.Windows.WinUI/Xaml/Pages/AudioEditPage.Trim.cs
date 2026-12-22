using CaptureTool.Presentation.Features.Audio;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Pages;

public sealed partial class AudioEditPage
{
    private uint? _trimPointer;
    private double _trimGrabOffset;

    private string FormatTime(TimeSpan time) => AudioWaveformLayout.FormatTime(time);
    private string FormatDuration(TimeSpan start, TimeSpan end) => FormatTime(end - start);

    private AudioWaveformViewport TrimViewport => AudioWaveformViewport.Playback(Waveform.ActualWidth, ViewModel.AudioDuration);

    private void AudioSurface_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Share one row when the toolbar and timestamps would leave less than 100 px for the waveform.
        bool compact = e.NewSize.Height < 64 + 100 + 64;
        Grid.SetRow(TrimToolbarHost, compact ? 2 : 0);
        Grid.SetColumn(TrimToolbarHost, compact ? 1 : 0);
        Grid.SetColumnSpan(TrimToolbarHost, compact ? 1 : 2);
        Grid.SetColumnSpan(TrimTimes, compact ? 1 : 2);
    }

    private void Waveform_SizeChanged(object sender, SizeChangedEventArgs e) => PositionTrimHandles();

    private void PositionTrimHandles()
    {
        var viewport = TrimViewport;
        double left = Waveform.Margin.Left;
        TrimStartOffset.X = left + viewport.GetX(ViewModel.TrimStart) - TrimStartHandle.Width;
        TrimEndOffset.X = left + viewport.GetX(ViewModel.TrimEnd);
    }

    private void TrimHandle_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_trimPointer != null || !ViewModel.CanTrim || !e.GetCurrentPoint(Waveform).Properties.IsLeftButtonPressed) return;
        var handle = (UIElement)sender;
        if (!handle.CapturePointer(e.Pointer)) return;
        handle.Focus(FocusState.Pointer);
        _trimPointer = e.Pointer.PointerId;
        var boundary = ReferenceEquals(sender, TrimStartHandle) ? ViewModel.TrimStart : ViewModel.TrimEnd;
        _trimGrabOffset = e.GetCurrentPoint(Waveform).Position.X - TrimViewport.GetX(boundary);
        e.Handled = true;
    }

    private void TrimHandle_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_trimPointer != e.Pointer.PointerId) return;
        MoveTrimHandle(sender, TrimViewport.GetTime(e.GetCurrentPoint(Waveform).Position.X - _trimGrabOffset));
        e.Handled = true;
    }

    private void TrimHandle_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_trimPointer != e.Pointer.PointerId) return;
        TrimHandle_PointerMoved(sender, e);
        ((UIElement)sender).ReleasePointerCapture(e.Pointer);
    }

    private void TrimHandle_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (_trimPointer == e.Pointer.PointerId) _trimPointer = null;
    }

    private void TrimHandle_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool shift = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) != 0;
        TimeSpan step = TimeSpan.FromMilliseconds(shift ? 1000 : 100);
        var boundary = ReferenceEquals(sender, TrimStartHandle) ? ViewModel.TrimStart : ViewModel.TrimEnd;
        TimeSpan? time = e.Key switch
        {
            VirtualKey.Left => boundary - step,
            VirtualKey.Right => boundary + step,
            VirtualKey.Home => TimeSpan.Zero,
            VirtualKey.End => ViewModel.AudioDuration,
            _ => null
        };
        if (!time.HasValue) return;
        MoveTrimHandle(sender, time.Value);
        e.Handled = true;
    }

    private void MoveTrimHandle(object sender, TimeSpan position)
    {
        if (ReferenceEquals(sender, TrimStartHandle)) ViewModel.UpdateTrimStart(position);
        else ViewModel.UpdateTrimEnd(position);
    }
}
