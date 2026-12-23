using System.Windows.Threading;
using Microsoft.Win32;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Windows' own switches, followed while the island runs: "Animation effects" (least motion), "Transparency
/// effects" (a solid island), the power (on battery the glass steps down, energy saver: light graphics).
/// </summary>
public partial class MainWindow
{
    private bool _sysReduced, _sysNoGlass;
    private DispatcherTimer? _sysSettle;
#if DEBUG
    private (bool OnBattery, bool Energy, bool Low)? _testPower;
#endif

    private void WatchSystemSettings()
    {
        _sysReduced = Motion.SystemReduced;
        _sysNoGlass = Motion.NoTransparency;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        try { global::Windows.System.Power.PowerManager.EnergySaverStatusChanged += OnEnergySaverChanged; }
        catch (Exception e) { Log.Write("energy saver: not followed: " + e.GetType().Name + ": " + e.Message); }
        // Windows' events are static: they would hold the window after it closed
        Closed += (_, _) =>
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            try { global::Windows.System.Power.PowerManager.EnergySaverStatusChanged -= OnEnergySaverChanged; } catch { /* never subscribed */ }
            _sysSettle?.Stop();
        };
        WatchBattery();
    }

    // a change in Windows' settings comes as a burst of messages: read them once it's over
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        _sysSettle ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) => { _sysSettle!.Stop(); CheckSystemSettings(); }, Dispatcher);
        _sysSettle.Stop();
        _sysSettle.Start();
    });

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange) Dispatcher.BeginInvoke(WatchBattery);
        else if (e.Mode == PowerModes.Resume) Dispatcher.BeginInvoke(OnResumed, DispatcherPriority.Background);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(OnScreensChanged, DispatcherPriority.Background);

    /// <summary>
    /// A screen came, went or changed its size or scale: the island goes straight to its place on the screens as they
    /// are now (Windows may have put the window anywhere; the look every 0.6 s would let it be seen there and then
    /// glide), and the glass takes a new picture of what is under it.
    /// </summary>
    private void OnScreensChanged()
    {
        if (_hwnd == IntPtr.Zero || _hidden || _dragging) return;
        UpdateEdge();
        FollowEdge(animate: false);
        if (IslandGlass) CaptureFrost();
    }

    /// <summary>Back from sleep: the screens, the power and Windows' settings may all have changed meanwhile.</summary>
    private void OnResumed()
    {
        Log.Write("resumed: the screens, the power and Windows' settings looked at again");
        CheckSystemSettings();
        WatchBattery();
        OnScreensChanged();
    }

    private void OnEnergySaverChanged(object? sender, object e) => Dispatcher.BeginInvoke(WatchBattery);

    private void CheckSystemSettings()
    {
        Motion.Forget();
        bool reduced = Motion.SystemReduced, noGlass = Motion.NoTransparency;
        if (reduced != _sysReduced)
        {
            _sysReduced = reduced;
            Log.Write("Windows' animation effects " + (reduced ? "off: least motion" : "on: motion as chosen"));
            ApplyMotionLevel();
            Remeasure();
        }
        if (noGlass != _sysNoGlass)
        {
            _sysNoGlass = noGlass;
            Log.Write("Windows' transparency effects " + (noGlass ? "off: a solid island" : "on: the glass as chosen"));
            ApplyGlass();
            ApplyScene();
            Remeasure();
        }
        if (IsLoaded) RefreshMotionChoice();
    }
}
