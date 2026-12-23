using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

/// <summary>
/// What the speakers play, drawn in time with it: the music widget's visualiser, the little bars on the folded
/// island, the bars and the wave on the music page (those used to pulse by a pattern of their own, not to the song).
/// The system's sound is captured only while one of them is on screen, something plays and it isn't silent; after
/// 2 s of silence, on pause, in a full-screen game or when none is left, capture and drawing stop completely
/// (nothing ticks at 30 fps for nothing) and the bars go back to their pattern.
/// </summary>
public partial class MainWindow
{
    private readonly AudioVisualizer _viz = new();
    private readonly List<WeakReference<VisualizerView>> _vizViews = [];
    private readonly DispatcherTimer _vizTimer = new() { Interval = TimeSpan.FromMilliseconds(1000.0 / 30) };
    private Color _vizColor = Colors.White;
    /// <summary>Tests: made-up bands instead of the sound (there may be nothing playing).</summary>
    private Func<float[]>? _vizDemo;
    private readonly BeatBars _pillBeat = new(4, AudioVisualizer.BandCount), _pageBeat = new(24, AudioVisualizer.BandCount);
    private bool _beatLive;
    /// <summary>The bass's hit now (0..1) for the music page's wave, while the sound is followed.</summary>
    private float? _beatBass;

    private VizStyle? MusicVizStyle => _settings.MusicViz switch { "bars" => VizStyle.Bars, "ring" => VizStyle.Ring, "off" => null, _ => VizStyle.Wave };

    private void RegisterViz(VisualizerView v)
    {
        if (_vizViews.Count == 0) _vizTimer.Tick += (_, _) => Measure("widget visualiser", VizFrame);
        _vizViews.Add(new WeakReference<VisualizerView>(v));
        v.Color = _vizColor;
    }

    private IEnumerable<VisualizerView> LiveVizViews()
    {
        _vizViews.RemoveAll(r => !r.TryGetTarget(out var v) || PresentationSource.FromVisual(v) == null && v.IsLoaded);
        foreach (var r in _vizViews) if (r.TryGetTarget(out var v) && v.IsVisible && !PausedHost(v)) yield return v;
    }

    private void VizFrame()
    {
        if (Morphing) return;   // the bars hold still for the moment the island moves
        float[] bands;
        if (_vizDemo != null) bands = _vizDemo();
        else { _viz.Frame(); bands = _viz.Bands; }
        foreach (var v in LiveVizViews()) { v.Color = _vizColor; v.Push(bands); }
        // the island's own bars, measured against the song itself
        _pillBeat.Step(bands);
        _pageBeat.Step(bands);
        _beatBass = _pageBeat.Bass;
        if (!_beatLive) { _beatLive = true; MusicBars.Follow(true); FollowEq(true); }
        PushEqBars(_pillBeat.Levels);
        if (MusicBars.IsVisible) MusicBars.Push(_pageBeat.Levels);
    }

    /// <summary>The sound isn't followed any more: the bars go back to their own pattern.</summary>
    private void StopBeat()
    {
        if (!_beatLive) return;
        _beatLive = false;
        _beatBass = null;
        _pillBeat.Reset();
        _pageBeat.Reset();
        MusicBars.Follow(false);
        FollowEq(false);
    }

    /// <summary>Once a second: start or stop the capture and the 30 fps drawing.</summary>
    private void VizControl()
    {
        bool widget = LiveVizViews().Any() && MusicVizStyle != null;
        bool pill = _eqRunning && EqBars.IsVisible;
        bool page = _mode == Mode.Expanded && TabMusic.IsChecked == true && (MusicBars.IsVisible || MusicWave.IsVisible);
        bool views = widget || pill || page;
        if (_vizDemo != null) { if (views && !_vizTimer.IsEnabled) _vizTimer.Start(); return; }
        bool want = views && _lastMedia?.IsPlaying == true && !_fullscreenHidden && !_gameMode
                    && (DateTime.Now - _viz.FailedAt).TotalSeconds > 30;
#if DEBUG
        want &= !_testNoSound;
#endif
        if (_viz.Running)
        {
            if (!want || _viz.SilentFor.TotalSeconds > 2)
            {
                _viz.Stop();
                _vizTimer.Stop();
                foreach (var v in LiveVizViews()) v.Clear();
                StopBeat();
            }
        }
        else if (want && _audio.Peak > 0.01f)
        {
            _viz.Start();
            if (_viz.Running) _vizTimer.Start();
        }
    }

    /// <summary>The visualiser of a music widget of this size, in the style chosen (null: off).</summary>
    private VisualizerView? MusicViz(WidgetSize size)
    {
        if (MusicVizStyle is not { } style || size == WidgetSize.Small) return null;
        var v = new VisualizerView { Kind = style };
        RegisterViz(v);
        return v;
    }

    /// <summary>The visualiser's colour: the cover's colour, lightened so it glows on the cover-tinted glass.</summary>
    private void SetVizColor(Color dominant)
    {
        _vizColor = Color.FromRgb((byte)(dominant.R + (255 - dominant.R) * 0.45), (byte)(dominant.G + (255 - dominant.G) * 0.45), (byte)(dominant.B + (255 - dominant.B) * 0.45));
    }
}
