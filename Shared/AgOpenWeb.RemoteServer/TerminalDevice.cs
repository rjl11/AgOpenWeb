// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AgOpenWeb.RemoteServer;

/// <summary>
/// The screen's brightness and the sound volume of a cab terminal that runs the host and shows it on its own screen
/// (Linux: a backlight the host may write, a mixer named in AGOPENWEB_MIXER as "card:control:lowest heard:highest"). A brightness
/// for day and one for night, and the volume, are kept in terminal.json. The buttons' light follows the brightness, day and night;
/// a button that can have any colour gets the one in AGOPENWEB_BUTTON_COLOUR (percent "red:green:blue"), or white.
/// Anywhere else there is nothing to set and the page shows no sliders.
/// </summary>
public sealed class TerminalDevice
{
    /// <summary>The lowest brightness, percent: the screen must stay readable, or it can't be set back.</summary>
    public const int DarkestPercent = 5;
    private const int DarkestRaw = 4;

    public sealed record Settings(int Day = 100, int Night = 40, int Volume = 20, bool IsDay = true);
    public sealed record State(int? Brightness, int? Volume);
    /// <summary>What the terminal's system says: fields and settings are in memory only; seconds until it switches off
    /// after the ignition did (null: the ignition is on).</summary>
    public sealed record Notices(bool Memory, int? OffIn);

    private readonly object _gate = new();
    private readonly string? _backlight, _mixerCard, _mixerControl;
    // The lights of the buttons, each with its share of the brightness: the white one, and the colours of a button that has them.
    private readonly (string Dir, double Share)[] _keys;
    private readonly int _mixerMin, _mixerMax;
    private readonly string _file, _uptime;
    private readonly string? _state;
    private readonly Action<string, string[]> _run;
    private Settings _now;

    public TerminalDevice(string file, string? mixer = null, string sys = "/sys/class", Action<string, string[]>? run = null,
        string? state = null, string uptime = "/proc/uptime", string? colour = null)
    {
        _file = file;
        _state = string.IsNullOrEmpty(state) ? null : state;
        _uptime = uptime;
        _run = run ?? Run;
        _backlight = Writable(Path.Combine(sys, "backlight"), "*");
        var share = (colour ?? "").Split(':').Select(p =>
            int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Clamp(n, 0, 100) / 100.0 : 1).ToArray();
        _keys = new[] { "*kbd_backlight", "red*status", "green*status", "blue*status" }
            .Select((name, i) => (Dir: Writable(Path.Combine(sys, "leds"), name), Share: i > 0 && share.Length == 3 ? share[i - 1] : 1))
            .Where(k => k.Dir is not null).Select(k => (k.Dir!, k.Share)).ToArray();
        if ((mixer ?? "").Split(':') is [{ Length: > 0 } card, { Length: > 0 } control, var min, var max]
            && int.TryParse(min, NumberStyles.None, CultureInfo.InvariantCulture, out _mixerMin)
            && int.TryParse(max, NumberStyles.None, CultureInfo.InvariantCulture, out _mixerMax) && _mixerMax > _mixerMin)
            (_mixerCard, _mixerControl) = (card, control);
        _now = Load();
    }

    /// <summary>There is something here to set or to tell.</summary>
    public bool Present => _backlight is not null || _mixerCard is not null || _state is not null;

    /// <summary>Read from the files the terminal's system keeps in AGOPENWEB_TERMINAL_STATE: "data" (ok or memory) and
    /// "ignition" (on, or off and the uptime at which it switches off). A file that is missing says nothing.</summary>
    public Notices Told
    {
        get
        {
            if (_state is null) return new Notices(false, null);
            int? offIn = null;
            if (Text(Path.Combine(_state, "ignition")).Split(' ') is ["off", var at]
                && double.TryParse(at, NumberStyles.Float, CultureInfo.InvariantCulture, out var end)
                && double.TryParse(Text(_uptime).Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var now))
                offIn = Math.Max(0, (int)Math.Ceiling(end - now));
            return new Notices(Text(Path.Combine(_state, "data")) == "memory", offIn);
        }
    }

    private static string Text(string file)
    {
        try { return File.ReadAllText(file).Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    public State Now
    {
        get { lock (_gate) return new State(_backlight is null ? null : _now.IsDay ? _now.Day : _now.Night, _mixerCard is null ? null : _now.Volume); }
    }

    /// <summary>Set what was kept, at the start.</summary>
    public void Restore()
    {
        lock (_gate) { WriteBrightness(); WriteVolume(); }
    }

    /// <summary>Change what is given (null: leave it) and keep it when <paramref name="save"/> says so: a slider
    /// being drawn sends many values and saves the last.</summary>
    public State Set(bool? day, int? brightness, int? volume, bool save)
    {
        lock (_gate)
        {
            var was = _now;
            if (day is { } d) _now = _now with { IsDay = d };
            if (brightness is { } b)
            {
                b = Math.Clamp(b, DarkestPercent, 100);
                _now = _now.IsDay ? _now with { Day = b } : _now with { Night = b };
            }
            if (volume is { } v) _now = _now with { Volume = Math.Clamp(v, 0, 100) };
            if (day is not null || brightness is not null) WriteBrightness();
            if (volume is not null && _now.Volume != was.Volume) WriteVolume();
            if (save || _now.IsDay != was.IsDay) Save();
            return Now;
        }
    }

    /// <summary>The eye sees steps of light by their ratio, so half the slider is less than half the light.</summary>
    public static int Light(int percent, int max) =>
        Math.Clamp((int)Math.Round(max * Math.Pow(percent / 100.0, 2)), Math.Min(DarkestRaw, max), max);

    private void WriteBrightness()
    {
        int percent = _now.IsDay ? _now.Day : _now.Night;
        foreach (var (dir, share) in _backlight is null ? _keys : _keys.Prepend((_backlight, 1)))
        {
            try
            {
                int max = int.Parse(File.ReadAllText(Path.Combine(dir, "max_brightness")).Trim(), CultureInfo.InvariantCulture);
                File.WriteAllText(Path.Combine(dir, "brightness"), ((int)Math.Round(Light(percent, max) * share)).ToString(CultureInfo.InvariantCulture));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException) { /* as it was */ }
        }
    }

    private void WriteVolume()
    {
        if (_mixerCard is null) return;
        // A mixer can be silent far up its scale (the MAX9850: 24 of 64 steps), so 1 % is the lowest step that is heard.
        int raw = _now.Volume == 0 ? 0 : (int)Math.Round(_mixerMin + (_mixerMax - _mixerMin) * _now.Volume / 100.0);
        _run("amixer", ["-q", "-c", _mixerCard, "set", _mixerControl!, raw.ToString(CultureInfo.InvariantCulture)]);
    }

    private static void Run(string program, string[] args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(program, args) { RedirectStandardError = true, RedirectStandardOutput = true });
            p?.WaitForExit(2000);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { /* no mixer program */ }
    }

    // The first directory of that name whose brightness this user may write.
    private static string? Writable(string root, string name)
    {
        if (!OperatingSystem.IsLinux() && root.StartsWith("/sys", StringComparison.Ordinal)) return null;
        try
        {
            return !Directory.Exists(root) ? null : Directory.GetDirectories(root, name).Order().FirstOrDefault(d =>
            {
                try { using var f = new FileStream(Path.Combine(d, "brightness"), FileMode.Open, FileAccess.Write); return true; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(_file)) ?? new Settings();
            return s with { Day = Math.Clamp(s.Day, DarkestPercent, 100), Night = Math.Clamp(s.Night, DarkestPercent, 100), Volume = Math.Clamp(s.Volume, 0, 100) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new Settings(); }
    }

    private void Save()
    {
        try
        {
            // Beside it and then in its place: a power cut leaves the old one or the new one.
            File.WriteAllText(_file + ".new", JsonSerializer.Serialize(_now));
            File.Move(_file + ".new", _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* kept until the restart */ }
    }
}
