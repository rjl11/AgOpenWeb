// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>The brightness and volume sliders (js/settings-panels.js, run in node on a page and a host stand-in).</summary>
[TestFixture]
public class TerminalSlidersTests
{
    [TestCase(1, TestName = "A quick host has both values at the end")]
    [TestCase(400, TestName = "A slow host loses neither when the other slider is drawn next")]
    [TestCase(1500, TestName = "A very slow host loses neither")]
    public void Both_sliders_are_kept(int hostMs)
    {
        Assert.That(Run("?hwkeys", hostMs, """
            for (const v of [80, 60, 51]) { draw('sa-bri', v); await W(20); }
            for (const v of [40, 30, 8]) { draw('sa-vol', v); await W(20); }
            await W(700 + 6 * hostMs);
            out([host.brightness, host.volume, host.saved, els['sa-bri'].value, els['sa-vol'].value, els['sa-brival'].textContent, most, sounds > 0].join());
            """), Is.EqualTo("51,8,51/8,51,8,51%,1,true"));
    }

    [Test]
    public void A_short_tone_is_heard_while_the_volume_is_drawn_and_none_for_the_brightness()
    {
        var r = Run("?hwkeys", 5, """
            for (let v = 60; v > 20; v--) { draw('sa-bri', v); await W(10); }
            await W(700); const quiet = sounds;
            const t = performance.now(); let v = 0;
            while (performance.now() - t < 1500) { draw('sa-vol', v++ % 50); await W(20); }
            out(quiet + ' ' + sounds);
            """).Split(' ').Select(int.Parse).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(r[0], Is.Zero, "brightness");
            Assert.That(r[1], Is.InRange(3, 5), "volume, 1.5 s");
        });
    }

    [Test]
    public void Another_browser_asks_nothing_and_shows_nothing() =>
        Assert.That(Run("", 1, "await W(50); out((els['sa-terminal'] || document.getElementById('sa-terminal')).hidden + ' ' + (asked + watched));"), Is.EqualTo("true 0"));

    [Test]
    public void The_slider_follows_the_colours() =>
        Assert.That(Run("?hwkeys", 1, """
            await W(50); const a = els['sa-bri'].value; mapIsDay = false; heard.daynight(); await W(50);
            out(a + ' ' + els['sa-bri'].value + ' ' + els['sa-terminal'].hidden);
            """), Is.EqualTo("100 40 false"));

    [Test]
    public void The_countdown_and_the_storage_warning_show_and_go() =>
        Assert.That(Run("?hwkeys", 1, """
            const off = document.getElementById('tw-off'), mem = document.getElementById('tw-mem'), all = [];
            const see = () => all.push((off.shown ? off.textContent : '-') + '|' + mem.shown);
            await W(20); see();
            showTerminalWarnings({ memory: true, offIn: 272 }); see();
            document.getElementById('#tw-mem button').on.click(); showTerminalWarnings({ memory: true, offIn: 0 }); see();
            showTerminalWarnings({ memory: true, offIn: null }); see();
            out(all.join('; '));
            """), Is.EqualTo("-|false; Ignition off: switching off in 4:32|true; Switching off|false; -|false"));

    private static string Run(string search, int hostMs, string body)
    {
        var js = File.ReadAllText(Path.Combine(ImageBehindCameraTests.WwwRoot(), "js", "settings-panels.js")).Replace("\r\n", "\n");
        var m = Regex.Match(js, @"\nconst saTerm = .*?(?=\nfunction populateScreenAlerts)", RegexOptions.Singleline);
        Assert.That(m.Success, "saTerm in js/settings-panels.js");
        return ImageBehindCameraTests.Node($$"""
            const hostMs = {{hostMs}}, els = {}, heard = {}, location = { search: '{{search}}' }, W = ms => new Promise(r => setTimeout(r, ms));
            let mapIsDay = true, sounds = 0, asked = 0, busy = 0, most = 0;
            const out = v => { process.stdout.write(String(v)); process.exit(0); };
            const document = { getElementById: id => els[id] || (els[id] = { hidden: id === 'sa-terminal', dataset: {}, on: {}, addEventListener(t, f) { this.on[t] = f; },
              shown: false, classList: { toggle(c, v) { els[id].shown = v; }, remove() { els[id].shown = false; } } }), querySelector: s => document.getElementById(s) };
            const tr = (s, p) => p ? s.replace('{t}', p.t) : s; let told = { memory: false, offIn: null }, watched = 0;
            const addEventListener = (t, f) => { heard[t] = f; }, Sounds = { play() { sounds++; } };
            // The host: a brightness for day and one for night, answered after hostMs.
            const kept = { true: 100, false: 40 }; let day = true;
            const host = { brightness: 100, volume: 20, saved: '' };
            const fetch = async url => {
              if (!url.includes('?')) { watched++; return { ok: true, status: 200, json: async () => ({ ...told }) }; }
              asked++; most = Math.max(most, ++busy);
              const q = new URLSearchParams(url.split('?')[1]); await W(hostMs); busy--;
              if (q.has('day')) day = q.get('day') === '1';
              if (q.has('brightness')) kept[day] = +q.get('brightness');
              if (q.has('volume')) host.volume = +q.get('volume');
              host.brightness = kept[day];
              if (q.has('save')) host.saved = host.brightness + '/' + host.volume;
              return { ok: true, json: async () => ({ brightness: host.brightness, volume: host.volume }) };
            };
            const draw = (id, v) => { els[id].value = String(v); els[id].on.input(); };
            """ + m.Value + "\nif (heard.daynight) heard.daynight();\n(async () => {\n" + body + "\n})();");
    }
}
