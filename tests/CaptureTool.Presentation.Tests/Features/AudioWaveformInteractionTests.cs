using CaptureTool.Domain.Audio;
using CaptureTool.Presentation.Features.Audio;
using FluentAssertions;

namespace CaptureTool.Presentation.Tests.Features;

[TestClass]
public sealed class AudioWaveformInteractionTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Drag_PreviewsSilentlyCommitsOnceAndRestoresOriginalPlayState(bool playing)
    {
        var interaction = Create(playing);
        var begin = interaction.BeginDrag(Seconds(8));
        begin.Should().Be(new AudioWaveformNavigationIntent(interaction.State.SourceId, AudioWaveformNavigationKind.BeginPreview, Seconds(3), false));
        interaction.Update(interaction.State.WithMedia(Seconds(20), Seconds(3), AudioWaveformMediaState.Paused));
        interaction.MoveDrag(Seconds(12.52));

        interaction.DisplayPosition.Should().Be(Seconds(12.52));
        interaction.State.Position.Should().Be(Seconds(3));
        interaction.CommitDrag().Should().Be(new AudioWaveformNavigationIntent(interaction.State.SourceId, AudioWaveformNavigationKind.CommitPreview, Seconds(12.52), playing));
        interaction.CommitDrag().Should().BeNull();
        interaction.State.Position.Should().Be(Seconds(3), "the player has not acknowledged the seek");
        interaction.Update(interaction.State.WithMedia(Seconds(20), Seconds(12.52), playing ? AudioWaveformMediaState.Playing : AudioWaveformMediaState.Paused));
        interaction.DisplayPosition.Should().Be(Seconds(12.52));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Cancel_RestoresOriginalTimeAndPlayState(bool playing)
    {
        var interaction = Create(playing);
        interaction.BeginDrag(Seconds(12));
        interaction.Update(interaction.State.WithMedia(Seconds(20), Seconds(3.1), AudioWaveformMediaState.Paused));
        interaction.MoveDrag(Seconds(18));

        interaction.CancelDrag().Should().Be(new AudioWaveformNavigationIntent(interaction.State.SourceId, AudioWaveformNavigationKind.CancelPreview, Seconds(3), playing));
        interaction.IsDragging.Should().BeFalse();
        interaction.CancelDrag().Should().BeNull();
    }

    [TestMethod]
    public void Resize_PreservesPreviewTimeAndConfirmedPosition()
    {
        var interaction = Create(true);
        interaction.BeginDrag(Seconds(12.52));
        var narrow = AudioWaveformViewport.Playback(320, Seconds(20));
        var wide = AudioWaveformViewport.Playback(1200, Seconds(20));

        narrow.GetTime(narrow.GetX(interaction.DisplayPosition)).Should().Be(Seconds(12.52));
        wide.GetTime(wide.GetX(interaction.DisplayPosition)).Should().Be(Seconds(12.52));
        interaction.IsDragging.Should().BeTrue();
        interaction.State.Position.Should().Be(Seconds(3));
        interaction.CommitDrag()!.Value.Position.Should().Be(Seconds(12.52));
    }

    [TestMethod]
    public void ReplacingSource_DiscardsOldGestureAndHoverWithoutResumingOldAudio()
    {
        var interaction = Create(true);
        Guid oldSource = interaction.State.SourceId;
        interaction.BeginDrag(Seconds(12));
        interaction.Update(State(false));

        interaction.State.SourceId.Should().NotBe(oldSource);
        interaction.IsDragging.Should().BeFalse();
        interaction.CancelDrag().Should().BeNull();
        interaction.CommitDrag().Should().BeNull();
        interaction.Hover(Seconds(9));
        interaction.Update(State(false));
        interaction.HoverPosition.Should().BeNull();
    }

    [TestMethod]
    public void Drag_ClampsBothEdgesAndIgnoresDuplicatePressOrOtherSeeks()
    {
        var interaction = Create(false);
        interaction.BeginDrag(Seconds(-2));
        interaction.DisplayPosition.Should().Be(TimeSpan.Zero);
        interaction.BeginDrag(Seconds(7)).Should().BeNull();
        interaction.Seek(Seconds(6)).Should().BeNull();
        interaction.Navigate(AudioWaveformNavigationKey.End).Should().BeNull();
        interaction.MoveDrag(Seconds(100));
        interaction.DisplayPosition.Should().Be(Seconds(20));
        interaction.CommitDrag()!.Value.Position.Should().Be(Seconds(20));
        interaction.MoveDrag(Seconds(1));
        interaction.IsDragging.Should().BeFalse();
    }

    [TestMethod]
    [DataRow(AudioWaveformAvailability.Loading)]
    [DataRow(AudioWaveformAvailability.Failed)]
    [DataRow(AudioWaveformAvailability.Unavailable)]
    public void WaveformAvailability_DoesNotBlockPlayableTimeline(AudioWaveformAvailability availability)
    {
        var interaction = new AudioWaveformInteraction(State(true).WithWaveform(availability));
        var intent = interaction.Seek(Seconds(8));
        intent!.Value.Position.Should().Be(Seconds(8));
        intent.Value.ShouldPlay.Should().BeTrue();
        interaction.State.Position.Should().Be(Seconds(3));
        interaction.State.MediaState.Should().Be(AudioWaveformMediaState.Playing);
    }

    [TestMethod]
    [DataRow(AudioWaveformMediaState.Loading)]
    [DataRow(AudioWaveformMediaState.Unavailable)]
    [DataRow(AudioWaveformMediaState.Failed)]
    [DataRow(AudioWaveformMediaState.Finalizing)]
    public void UnavailableMedia_DisablesNavigationAndAbandonsGesture(AudioWaveformMediaState mediaState)
    {
        var interaction = Create(true);
        interaction.BeginDrag(Seconds(10));
        interaction.Update(interaction.State.WithMedia(Seconds(20), Seconds(3), mediaState));
        AssertCannotNavigate(interaction);
        interaction.CancelDrag().Should().BeNull();
    }

    [TestMethod]
    public void UnknownOrZeroDurationAndCaptureMode_DisableNavigation()
    {
        AssertCannotNavigate(new AudioWaveformInteraction(State(true).WithMedia(null, Seconds(3), AudioWaveformMediaState.Playing)));
        AssertCannotNavigate(new AudioWaveformInteraction(State(false).WithMedia(TimeSpan.Zero, TimeSpan.Zero, AudioWaveformMediaState.Ready)));
        AssertCannotNavigate(new AudioWaveformInteraction(new(Guid.NewGuid(), AudioWaveformMode.Capture, Seconds(3), Seconds(3),
            AudioWaveformMediaState.Recording, AudioWaveformAvailability.Loading)));
    }

    [TestMethod]
    [DataRow(AudioWaveformNavigationKey.Left, false, 2d)]
    [DataRow(AudioWaveformNavigationKey.Right, false, 4d)]
    [DataRow(AudioWaveformNavigationKey.Left, true, 0d)]
    [DataRow(AudioWaveformNavigationKey.Right, true, 13d)]
    [DataRow(AudioWaveformNavigationKey.Home, false, 0d)]
    [DataRow(AudioWaveformNavigationKey.End, false, 20d)]
    public void Keyboard_UsesBoundedTimeAndPreservesPlayState(AudioWaveformNavigationKey key, bool shift, double target)
    {
        var interaction = Create(true);
        interaction.Navigate(key, shift).Should().Be(new AudioWaveformNavigationIntent(interaction.State.SourceId, AudioWaveformNavigationKind.Seek, Seconds(target), true));
        interaction.State.Position.Should().Be(Seconds(3));
    }

    [TestMethod]
    public void Hover_IsSecondaryAndDoesNotMoveConfirmedOrPreviewHead()
    {
        var interaction = Create(false);
        interaction.Hover(Seconds(30));
        interaction.HoverPosition.Should().Be(Seconds(20));
        interaction.DisplayPosition.Should().Be(Seconds(3));
        interaction.BeginDrag(Seconds(8));
        interaction.Hover(Seconds(9));
        interaction.HoverPosition.Should().BeNull();
        interaction.DisplayPosition.Should().Be(Seconds(8));
    }

    [TestMethod]
    public void ExternalNavigation_UpdatesTheSameConfirmedPosition()
    {
        var interaction = Create(false);
        interaction.Update(interaction.State.WithMedia(Seconds(20), Seconds(18), AudioWaveformMediaState.Paused));
        interaction.DisplayPosition.Should().Be(Seconds(18));
        interaction.Navigate(AudioWaveformNavigationKey.Right, shift: true)!.Value.Position.Should().Be(Seconds(20));
    }

    [TestMethod]
    public void DurationCorrection_ClampsPreviewAndOriginalCancelPosition()
    {
        var interaction = Create(false);
        interaction.BeginDrag(Seconds(19));
        interaction.Update(interaction.State.WithMedia(Seconds(2), Seconds(2), AudioWaveformMediaState.Paused));
        interaction.DisplayPosition.Should().Be(Seconds(2));
        interaction.CancelDrag()!.Value.Position.Should().Be(Seconds(2));
    }

    [TestMethod]
    public void State_RequiresDataForReadyButAcceptsVerifiedSilence()
    {
        Action missing = () => State(false).WithWaveform(AudioWaveformAvailability.Ready);
        missing.Should().Throw<ArgumentException>();
        var silence = new AudioWaveformEnvelope(Seconds(20), [new(TimeSpan.Zero, Seconds(20), 0)]);
        var ready = State(false).WithWaveform(AudioWaveformAvailability.Ready, silence);
        ready.CanSeek.Should().BeTrue();
        ready.Envelope.Should().BeSameAs(silence);
        ready.WithWaveform(AudioWaveformAvailability.Failed).Envelope.Should().BeNull();
    }

    [TestMethod]
    public void Keyboard_DoesNotOverflowAtMaximumDuration()
    {
        var interaction = new AudioWaveformInteraction(State(false).WithMedia(TimeSpan.MaxValue, TimeSpan.MaxValue - Seconds(.5), AudioWaveformMediaState.Paused));
        interaction.Navigate(AudioWaveformNavigationKey.Right, shift: true)!.Value.Position.Should().Be(TimeSpan.MaxValue);
    }

    private static void AssertCannotNavigate(AudioWaveformInteraction interaction)
    {
        interaction.State.CanSeek.Should().BeFalse();
        interaction.Seek(Seconds(1)).Should().BeNull();
        interaction.BeginDrag(Seconds(1)).Should().BeNull();
        interaction.Navigate(AudioWaveformNavigationKey.Home).Should().BeNull();
        interaction.Hover(Seconds(1));
        interaction.HoverPosition.Should().BeNull();
    }

    private static AudioWaveformInteraction Create(bool playing) => new(State(playing));
    private static AudioWaveformState State(bool playing) => new(Guid.NewGuid(), AudioWaveformMode.Playback, Seconds(20), Seconds(3),
        playing ? AudioWaveformMediaState.Playing : AudioWaveformMediaState.Paused, AudioWaveformAvailability.Unavailable);
    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}
