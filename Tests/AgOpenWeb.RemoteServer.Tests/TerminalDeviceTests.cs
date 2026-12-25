// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using AgOpenWeb.RemoteServer;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// Brightness and volume of a cab terminal (<see cref="TerminalDevice"/>) on a stand-in of /sys/class: one brightness
/// for day and one for night, never a dark screen, kept over a restart, and only for the terminal's own screen.
/// </summary>
[TestFixture]
public class TerminalDeviceTests
{
    private string _dir = "", _file = "";
    private readonly List<string> _ran = new();

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "aow-terminal-" + Guid.NewGuid().ToString("N"));
        _file = Path.Combine(_dir, "terminal.json");
        _ran.Clear();
        foreach (var d in new[] { "backlight/backlight", "leds/white_kbd_backlight", "leds/red_status", "leds/green_status", "leds/blue_status", "leds/mmc0" })
        {
            Directory.CreateDirectory(Path.Combine(_dir, d));
            File.WriteAllText(Path.Combine(_dir, d, "max_brightness"), "255\n");
            File.WriteAllText(Path.Combine(_dir, d, "brightness"), "77\n");
        }
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_dir, true);

    private TerminalDevice Make(string? mixer = "Card:Headphone:32:63") =>
        new(_file, mixer, _dir, (program, args) => _ran.Add(program + " " + string.Join(' ', args)));

    private int Raw(string dir) => int.Parse(File.ReadAllText(Path.Combine(_dir, dir, "brightness")));

    [Test]
    public void Day_and_night_have_their_own_brightness_kept_over_a_restart()
    {
        var t = Make();
        t.Set(true, 80, null, true);
        t.Set(false, 30, null, true);
        Assert.That(t.Set(true, null, null, false).Brightness, Is.EqualTo(80));
        var again = Make();
        Assert.Multiple(() =>
        {
            Assert.That(again.Now.Brightness, Is.EqualTo(80), "it was day");
            Assert.That(again.Set(false, null, null, false).Brightness, Is.EqualTo(30));
        });
    }

    [TestCase(100, 255)]
    [TestCase(50, 64)]
    [TestCase(5, 4)]
    [TestCase(0, 4)]
    [TestCase(-20, 4)]
    [TestCase(900, 255)]
    public void The_screen_never_goes_dark(int percent, int raw)
    {
        Make().Set(true, percent, null, false);
        Assert.That(Raw("backlight/backlight"), Is.EqualTo(raw));
    }

    [Test]
    public void The_buttons_are_lit_as_the_screen_day_and_night_and_other_lights_left_alone()
    {
        var t = Make();
        t.Set(true, 100, null, false);
        Assert.That(Raw("leds/white_kbd_backlight"), Is.EqualTo(255));
        t.Set(false, 50, null, false);
        Assert.That((Raw("leds/white_kbd_backlight"), Raw("leds/mmc0")), Is.EqualTo((64, 77)));
    }

    [TestCase(null, 64, 64, 64)]
    [TestCase("100:50:0", 64, 32, 0)]
    [TestCase("blue", 64, 64, 64, Description = "not a colour: white")]
    public void The_coloured_button_has_its_colour_at_the_screens_brightness(string? colour, int red, int green, int blue)
    {
        new TerminalDevice(_file, null, _dir, (_, _) => { }, colour: colour).Set(true, 50, null, false);
        Assert.That((Raw("leds/red_status"), Raw("leds/green_status"), Raw("leds/blue_status")), Is.EqualTo((red, green, blue)));
    }

    [Test]
    public void The_volume_goes_to_the_mixer_when_it_changes()
    {
        var t = Make();
        t.Set(null, null, 50, false);
        t.Set(null, null, 50, true);
        t.Set(null, null, 1, false);
        t.Set(null, null, 0, false);
        t.Set(null, null, 400, false);
        Assert.That(_ran, Is.EqualTo(new[] { 48, 32, 0, 63 }.Select(v => $"amixer -q -c Card set Headphone {v}")));
    }

    [Test]
    public void The_start_sets_what_was_kept()
    {
        Make().Set(false, 50, 30, true);
        File.WriteAllText(Path.Combine(_dir, "backlight/backlight/brightness"), "255");
        _ran.Clear();
        Make().Restore();
        Assert.That((Raw("backlight/backlight"), _ran.Single()), Is.EqualTo((64, "amixer -q -c Card set Headphone 41")));
    }

    [Test]
    public void A_broken_file_is_the_default()
    {
        File.WriteAllText(_file, "{ no");
        Assert.That(Make().Now, Is.EqualTo(new TerminalDevice.State(100, 20)));
    }

    [Test]
    public void Without_a_backlight_and_a_mixer_there_is_nothing_to_set()
    {
        Directory.Delete(Path.Combine(_dir, "backlight"), true);
        Assert.Multiple(() =>
        {
            Assert.That(Make(null).Present, Is.False);
            Assert.That(Make("Card").Present, Is.False);
            Assert.That(Make("Card:Headphone:63").Present, Is.False);
            Assert.That(Make().Now, Is.EqualTo(new TerminalDevice.State(null, 20)));
        });
    }

    [TestCase("ok", "on", false, null)]
    [TestCase("memory", "on", true, null)]
    [TestCase("ok", "off 1300", false, 100)]
    [TestCase("ok", "off 1100", false, 0, Description = "past the time: about to go")]
    [TestCase(null, null, false, null, Description = "the files are not there yet")]
    [TestCase("ok", "off soon", false, null)]
    public void The_systems_warnings_are_told(string? data, string? ignition, bool memory, int? offIn)
    {
        if (data is not null) File.WriteAllText(Path.Combine(_dir, "data"), data + "\n");
        if (ignition is not null) File.WriteAllText(Path.Combine(_dir, "ignition"), ignition + "\n");
        File.WriteAllText(Path.Combine(_dir, "uptime"), "1200.40 900.00\n");
        var t = new TerminalDevice(_file, null, _dir, (_, _) => { }, _dir, Path.Combine(_dir, "uptime"));
        Assert.That(t.Told, Is.EqualTo(new TerminalDevice.Notices(memory, offIn)));
    }

    [Test]
    public void Without_a_state_directory_nothing_is_told() =>
        Assert.That(Make().Told, Is.EqualTo(new TerminalDevice.Notices(false, null)));

    [TestCase(true, 200, "{\"brightness\":60,\"volume\":20,\"memory\":false,\"offIn\":null}")]
    [TestCase(false, 403, "this screen only")]
    public void Only_the_terminals_own_screen_may_change_it(bool local, int status, string body)
    {
        var t = Make();
        var r = RemoteServerHost.ChangeTerminal(new(new Dictionary<string, string> { ["brightness"] = "60" }, [], local), t);
        Assert.That((r.Status, Encoding.UTF8.GetString(r.Body), t.Now.Brightness), Is.EqualTo((status, body, local ? 60 : 100)));
    }
}
