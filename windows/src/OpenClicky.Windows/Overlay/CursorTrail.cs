//
//  CursorTrail.cs
//  PleyCompanion 0.13.0
//
//  The Éclat's comet trail in flight: up to five echoes of the arrow, 40 ms apart, from 35 % down to
//  5 % opacity. Each echo is an Image of one frozen bitmap (PleyCursorView.RenderEcho), placed where
//  the arrow was; no blur or effect is computed per frame. Off with reduced motion and high contrast.
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenClicky.Core.Pointing;

namespace OpenClicky.Windows.Overlay;

internal sealed class CursorTrail
{
    private const int MaximumEchoes = 5;
    private const int SampleCapacity = 48;

    private readonly Image[] echoes = new Image[MaximumEchoes];
    private readonly RotateTransform[] echoRotations = new RotateTransform[MaximumEchoes];
    private readonly (double Time, Point Center, double Rotation)[] samples = new (double, Point, double)[SampleCapacity];
    private int sampleCount;
    private int newestSample = -1;
    private bool isVisible;

    public CursorTrail()
    {
        for (var index = 0; index < MaximumEchoes; index++)
        {
            echoRotations[index] = new RotateTransform(-35);
            echoes[index] = new Image
            {
                Width = PleyCursorView.ArrowSize,
                Height = PleyCursorView.ArrowSize,
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = echoRotations[index],
            };
        }
    }

    public IReadOnlyList<UIElement> Elements => echoes;

    /// <summary>Whether an echo is on screen (the overlay keeps drawing until the trail has caught up).</summary>
    public bool IsVisible => isVisible;

    public void SetBitmap(ImageSource? bitmap)
    {
        foreach (var echo in echoes) echo.Source = bitmap;
    }

    /// <summary>Where the arrow's centre was at <paramref name="time"/>.</summary>
    public void Record(double time, Point center, double rotation)
    {
        newestSample = (newestSample + 1) % SampleCapacity;
        samples[newestSample] = (time, center, rotation);
        sampleCount = Math.Min(sampleCount + 1, SampleCapacity);
    }

    public void Clear()
    {
        if (sampleCount == 0 && !isVisible) return;
        sampleCount = 0;
        newestSample = -1;
        Hide();
    }

    public void Hide()
    {
        if (!isVisible) return;
        isVisible = false;
        foreach (var echo in echoes) echo.Opacity = 0;
    }

    /// <summary>Places each echo where the arrow was <c>index × spacing</c> ago; an echo with nothing that old stays hidden.</summary>
    public void Update(double now, CursorChoreography choreography, double opacity, Action<UIElement, double, double> place)
    {
        var count = Math.Min(choreography.TrailEchoes, MaximumEchoes);
        if (count <= 0 || sampleCount == 0 || opacity <= 0.001 || echoes[0].Source is null)
        {
            Hide();
            return;
        }
        var anyShown = false;
        for (var index = 0; index < MaximumEchoes; index++)
        {
            var echo = echoes[index];
            if (index >= count || !TryFindSample(now - (index + 1) * choreography.TrailSpacingSeconds, out var sample))
            {
                echo.Opacity = 0;
                continue;
            }
            echo.Opacity = choreography.TrailOpacity(index + 1) * opacity;
            echoRotations[index].Angle = sample.Rotation;
            place(echo, sample.Center.X - PleyCursorView.ArrowSize / 2, sample.Center.Y - PleyCursorView.ArrowSize / 2);
            anyShown = true;
        }
        isVisible = anyShown;
    }

    /// <summary>The newest sample at or before <paramref name="time"/>, if one is recorded.</summary>
    private bool TryFindSample(double time, out (double Time, Point Center, double Rotation) found)
    {
        for (var offset = 0; offset < sampleCount; offset++)
        {
            var sample = samples[(newestSample - offset + SampleCapacity) % SampleCapacity];
            if (sample.Time <= time)
            {
                found = sample;
                return true;
            }
        }
        found = default;
        return false;
    }
}
