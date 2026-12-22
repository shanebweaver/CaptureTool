using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace CaptureTool.Presentation.Windows.WinUI.Xaml.Controls;

/// <summary>Coordinates the floating mode toolbars owned by one editor page.</summary>
internal sealed class FloatingToolbarAnimator
{
    private const double HiddenOffset = -8;
    private readonly Dictionary<FrameworkElement, Storyboard> _animations = [];

    public void StopAll()
    {
        foreach (Storyboard animation in _animations.Values) animation.Stop();
        _animations.Clear();
    }

    public void SetVisible(FrameworkElement host, bool show)
    {
        if (_animations.Remove(host, out var previous)) previous.Stop();
        host.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        host.Opacity = show ? 1 : 0;
        GetTranslation(host).Y = show ? 0 : HiddenOffset;
    }

    public void Animate(FrameworkElement host, bool show)
    {
        if (!show && host.Visibility == Visibility.Collapsed) return;

        // Start where the previous transition left off if the mode toggles rapidly.
        var translate = GetTranslation(host);
        double opacity = host.Opacity;
        double offset = translate.Y;
        if (_animations.Remove(host, out var previous)) previous.Stop();
        host.Visibility = Visibility.Visible;

        var storyboard = new Storyboard();
        var easing = show ? EasingMode.EaseOut : EasingMode.EaseIn;
        AddDoubleAnimation(storyboard, host, nameof(UIElement.Opacity), opacity, show ? 1 : 0,
            130, new SineEase { EasingMode = easing });
        AddDoubleAnimation(storyboard, translate, nameof(TranslateTransform.Y), offset, show ? 0 : HiddenOffset,
            160, new SineEase { EasingMode = easing });

        _animations[host] = storyboard;
        storyboard.Completed += (_, _) =>
        {
            if (_animations.TryGetValue(host, out var active) && active == storyboard)
            {
                _animations.Remove(host);
                SetVisible(host, show);
            }
        };
        storyboard.Begin();
    }

    private static TranslateTransform GetTranslation(FrameworkElement host)
    {
        if (host.RenderTransform is TranslateTransform translate)
        {
            return translate;
        }

        translate = new TranslateTransform();
        host.RenderTransform = translate;
        return translate;
    }

    private static void AddDoubleAnimation(
        Storyboard storyboard,
        DependencyObject target,
        string targetProperty,
        double from,
        double to,
        int durationMilliseconds,
        EasingFunctionBase easingFunction)
    {
        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(durationMilliseconds),
            EasingFunction = easingFunction,
            EnableDependentAnimation = true
        };

        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, targetProperty);
        storyboard.Children.Add(animation);
    }
}
