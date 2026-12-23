using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>Weather tab: tiles like in the iOS weather app.</summary>
public partial class MainWindow
{
    private readonly WeatherService _weather = new();
    private readonly DispatcherTimer _weatherRefresh = new() { Interval = TimeSpan.FromMinutes(15) };

    private async Task InitWeatherAsync()
    {
        CityBox.Text = _settings.City;
        DrawPressureArc(PressureArcBg, 1);
        _weatherRefresh.Tick += async (_, _) => await RefreshWeatherAsync();
        _weatherRefresh.Start();
        // the last weather at once (marked with its time if old), the fresh one when the network answers
        if (_lastWeather == null && WeatherService.LoadSaved(_settings.City) is { } saved) ApplyWeather(saved);
        // after sleep the weather is hours old: ask again as soon as the network is back
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
            Dispatcher.BeginInvoke(async () => { await Task.Delay(5000); _weatherFailures = 0; await RefreshWeatherAsync(); });
        };
        await RefreshWeatherAsync();
    }

    private bool _weatherLoaded;
    private int _weatherFailures;

    private int _weatherAsk;

    private async Task RefreshWeatherAsync()
    {
        WeatherStatus.Text = L.T("Обновляю…");
        // the city as it was asked for, and which request this is: a late answer for the city before (changed while it
        // was on its way) is dropped, never shown or saved under the new city's name
        var city = _settings.City.Trim();
        int ask = ++_weatherAsk;
        try
        {
            var place = await _weather.ResolveAsync(city);
            if (ask != _weatherAsk) return;
            if (place == null)
            {
                WeatherStatus.Text = string.IsNullOrWhiteSpace(_settings.City) ? L.T("Впишите город и нажмите Enter") : L.T("Город не найден");
                HomeWDesc.Text = L.T("Укажите город");
                _weatherRefresh.Interval = TimeSpan.FromMinutes(15);
                return;
            }
            var fresh = await _weather.GetAsync(place) with { City = city, FetchedAt = DateTime.Now };
            if (ask != _weatherAsk) return;
            ApplyWeather(fresh);
            if (!Settings.ReadOnly) WeatherService.Save(fresh);
            WeatherStatus.Text = L.T("Обновлено в ") + DateTime.Now.ToString("HH:mm");
            _weatherLoaded = true;
            _weatherFailures = 0;
            _weatherRefresh.Interval = TimeSpan.FromMinutes(15);
        }
        catch (Exception ex) when (ask == _weatherAsk)
        {
            // Typical right after Windows starts: the island is up before the network is.
            // The city is still saved - just try again soon (5 s, 10 s, 20 s … up to a minute).
            _weatherFailures++;
            if (_weatherFailures == 1 || _weatherFailures % 20 == 0) Log.Write("weather: " + ex.Message);
            var retry = TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Min(4, _weatherFailures - 1))));
            _weatherRefresh.Interval = retry;
            WeatherStatus.Text = L.F("Нет связи, повторю через {0} с", (int)retry.TotalSeconds);
            if (!_weatherLoaded) HomeWDesc.Text = L.F("{0} · жду сеть…", _settings.City);
        }
        catch (Exception ex) { Log.Write("weather: an older request (" + city + "): " + ex.GetType().Name); }   // the newer one tells
    }

    /// <summary>Tests: the weather on screen is made up; real updates (the user's city) must not replace it.</summary>
    private bool _weatherFrozen;

    private void ApplyWeather(WeatherData w)
    {
        if (_weatherFrozen) return;
        _lastWeather = w;
        UpdateFrost();
        string glyph = WeatherService.Glyph(w.Code, w.IsDay);
        string desc = WeatherService.Describe(w.Code);
        Brush iconBrush = glyph is "☀" or "⛅"
            ? (Brush)FindResource("Warm")
            : new SolidColorBrush(Color.FromRgb(0xA8, 0xC4, 0xE0));

        CompactWeatherIcon.Text = HomeWIcon.Text = NowIcon.Text = glyph;
        CompactWeatherIcon.Foreground = HomeWIcon.Foreground = NowIcon.Foreground = iconBrush;
        CompactTemp.Text = HomeWTemp.Text = NowTemp.Text = Deg(w.Temp);
        HomeWDesc.Text = $"{desc} · {w.Place}";

        NowPlace.Text = w.Place.ToUpperInvariant();
        NowDesc.Text = desc;
        NowFeels.Text = L.F("Ощущается {0} · ↑{1} ↓{2}", Deg(w.FeelsLike), Deg(w.Max), Deg(w.Min));

        WindSpeed.Text = L.F("{0:0.#} м/с", w.WindSpeed);
        WindDir.Text = WeatherService.Compass(w.WindFrom);
        WindArrow.Angle = w.WindFrom + 180; // where the wind blows to

        HumidityText.Text = $"{Math.Round(w.Humidity)}%";
        HumidityScale.ScaleX = Math.Clamp(w.Humidity / 100, 0, 1);
        DewText.Text = w.Humidity < 35 ? L.T("Сухо") : w.Humidity < 65 ? L.T("Комфортно") : w.Humidity < 85 ? L.T("Влажно") : L.T("Очень влажно");

        PressureText.Text = Math.Round(w.PressureMm).ToString();
        DrawPressureArc(PressureArc, Math.Clamp((w.PressureMm - 720) / 70, 0.02, 1));

        // sun on its arc: by the city's own clock (sunrise and sunset are its times), not the PC's
        double t = (w.PlaceNow - w.Sunrise).TotalMinutes / Math.Max(1, (w.Sunset - w.Sunrise).TotalMinutes);
        bool day = t is >= 0 and <= 1;
        t = Math.Clamp(t, 0, 1);
        double x = (1 - t) * (1 - t) * 4 + 2 * (1 - t) * t * 60 + t * t * 116;
        double y = (1 - t) * (1 - t) * 40 + 2 * (1 - t) * t * -18 + t * t * 40;
        Canvas.SetLeft(SunDot, x - 6);
        Canvas.SetTop(SunDot, y - 6);
        SunDot.Opacity = day ? 1 : 0.35;
        SunriseText.Text = "↑ " + w.Sunrise.ToString("HH:mm");
        SunsetText.Text = "↓ " + w.Sunset.ToString("HH:mm");

        UvText.Text = Math.Round(w.Uv).ToString();
        UvDesc.Text = w.Uv < 3 ? L.T("Низкий") : w.Uv < 6 ? L.T("Умеренный") : w.Uv < 8 ? L.T("Высокий") : w.Uv < 11 ? L.T("Очень высокий") : L.T("Экстремальный");
        Canvas.SetLeft(UvMarker, Math.Clamp(w.Uv / 11, 0, 1) * 122 - 5);

        PrecipText.Text = L.F("{0:0.#} мм", w.PrecipToday);
        PrecipDesc.Text = w.PrecipNow > 0
            ? L.F("Сейчас идёт: {0:0.#} мм · вероятность {1}%", w.PrecipNow, Math.Round(w.PrecipChance))
            : L.F("За сегодня · вероятность {0}%", Math.Round(w.PrecipChance));

        HoursPanel.Children.Clear();
        foreach (var h in w.Hours.Take(4))
        {
            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            col.Children.Add(new TextBlock { Text = h.Time.ToString("HH"), FontSize = 10.5, Foreground = (Brush)FindResource("Fg3"), HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = WeatherService.Glyph(h.Code, h.IsDay), FontFamily = (FontFamily)FindResource("SymbolFont"), FontSize = 15, Margin = new Thickness(0, 5, 0, 5), HorizontalAlignment = HorizontalAlignment.Center });
            col.Children.Add(new TextBlock { Text = Deg(h.Temp), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center });
            HoursPanel.Children.Add(col);
        }
    }

    /// <summary>240° gauge arc, filled to <paramref name="fraction"/>.</summary>
    private static void DrawPressureArc(System.Windows.Shapes.Path path, double fraction)
    {
        const double cx = 39, cy = 38, r = 32, start = 210, sweep = 240;
        Point P(double deg) => new(cx + r * Math.Cos(deg * Math.PI / 180), cy - r * Math.Sin(deg * Math.PI / 180));
        double end = start - sweep * fraction;
        var fig = new PathFigure { StartPoint = P(start), IsClosed = false };
        fig.Segments.Add(new ArcSegment(P(end), new Size(r, r), 0, sweep * fraction > 180, SweepDirection.Clockwise, true));
        path.Data = new PathGeometry([fig]);
    }

    private static string Deg(double t) => $"{(int)Math.Round(t)}°";

    private async void CityBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _settings.City = CityBox.Text.Trim();
        _settings.Save();
        Keyboard.ClearFocus();
        await RefreshWeatherAsync();
    }

    private async void RefreshWeather_Click(object sender, RoutedEventArgs e)
    {
        if (CityBox.Text.Trim() != _settings.City)
        {
            _settings.City = CityBox.Text.Trim();
            _settings.Save();
        }
        await RefreshWeatherAsync();
    }

    private void HomeWeather_Click(object sender, MouseButtonEventArgs e)
    {
        if (!_justDragged) TabWeather.IsChecked = true;
    }
}
