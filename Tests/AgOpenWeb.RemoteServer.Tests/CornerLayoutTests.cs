// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The clock, the camera pad and the roll gauge on a small screen (<c>placeCorner</c> in js/skia-setup.js, run in node
/// on stand-ins that take their place from the styles it sets): on 800 x 480 with a line active the clock lay on the
/// right nav's steer button, and the gauge stood in the light bar's cells, lifted by the narrow SIM button in the
/// middle of the screen. Where the gauge still reaches the light bar, the bar's cells stay clear of it.
/// </summary>
[TestFixture]
public class CornerLayoutTests
{
    // Rects as measured in the page: left, top, right, bottom.
    private const string Small = "const vw = 800, vh = 480; const NAV = [727, 56, 800, 396], BARS = [[371, 303, 429, 337], [0, 0, 0, 0], [99, 343, 702, 401], [22, 407, 778, 480]];";
    private const string SimOpen = "const vw = 800, vh = 480; const NAV = [727, 56, 800, 396], BARS = [[0, 0, 0, 0], [60, 293, 740, 337], [99, 343, 702, 401], [22, 407, 778, 480]];";
    private const string Large = "const vw = 1920, vh = 1080; const NAV = [1847, 56, 1920, 396], BARS = [[931, 903, 989, 937], [0, 0, 0, 0], [659, 943, 1262, 1001], [582, 1007, 1338, 1080]];";

    [TestCase(Small, TestName = "Small_screen_the_clock_pad_and_gauge_cover_nothing")]
    [TestCase(SimOpen, TestName = "Small_screen_with_the_simulator_bar_they_cover_nothing")]
    [TestCase(Large, TestName = "Large_screen_they_cover_nothing")]
    public void The_corner_covers_nothing(string screen)
    {
        var r = Place(screen);
        Assert.That(r.GetProperty("over").GetString(), Is.Empty);
    }

    [Test]
    public void On_a_small_screen_the_gauge_stands_under_the_light_bar()
    {
        // The light bar's cells end at y = 70 there.
        Assert.That(Place(Small).GetProperty("gaugeTop").GetDouble(), Is.GreaterThan(70));
    }

    [Test]
    public void On_a_large_screen_they_keep_their_own_places()
    {
        var r = Place(Large);
        Assert.That(r.GetProperty("styles").GetString(), Is.EqualTo("|||"));
    }

    // The bar's width and centre, and the limits either side: the width and the shift it gets.
    [TestCase(756, 400, 68, 800, 732, 34, TestName = "Beside_the_left_nav_on_a_small_screen_the_bottom_bar_is_narrower_and_moves")]
    [TestCase(600, 400, 68, 800, 600, 0, TestName = "A_bottom_bar_that_fits_stays")]
    [TestCase(700, 400, 68, 800, 700, 18, TestName = "A_bottom_bar_that_fits_beside_the_left_nav_only_moves")]
    [TestCase(700, 400, 0, 727, 700, -23, TestName = "A_bottom_bar_moves_away_from_the_right_nav_too")]
    public void The_bottom_bar_stays_clear_of_the_navs(int w, int mid, int from, int to, int width, int shift)
    {
        var r = Node(Part("skia-setup.js", @"\nfunction fitBar\(.*?\n\}\n") + $"const f = fitBar({w}, {mid}, {from}, {to}); process.stdout.write(f.width + ' ' + f.shift);");
        Assert.That(r, Is.EqualTo($"{width} {shift}"));
    }

    [TestCase("", 1.0, TestName = "With_no_gauge_near_the_light_bar_keeps_its_size")]
    [TestCase("{ left: 583, top: 87 }", 1.0, TestName = "With_the_gauge_under_it_the_light_bar_keeps_its_size")]
    [TestCase("{ left: 583, top: 47 }", 0.75, TestName = "With_the_gauge_beside_it_the_light_bar_is_narrower")]
    [TestCase("{ left: 583, top: 56 }, { left: 583, top: 300 }", 0.75, TestName = "With_the_nav_beside_it_the_light_bar_is_narrower")]
    public void The_light_bar_stays_clear_of_the_gauge(string gauge, double most)
    {
        var bar = Part("map-layers.js", @"\nfunction lightbarSk\(canvas\) \{.*?\n(?=// Steer bar)");
        var r = JsonDocument.Parse(Node($$"""
            const tick = { guidanceActive: true, crossTrackError: 0.16 }, config = { autosteer: { guidanceBarOn: true, lightbarEnabled: true, cmPerPixel: 5 } };
            const tramLightsEl = { classList: { contains: () => false } }, besideHud = [{{gauge}}];
            const LB_TRAM_W = 0, hudK = 1, lbHalfW = 40, vw = 800, lbCy = 62, mapL = 0;
            const ckColor = c => c, SKP = { lbFill: { setColor() {} } };
            const CK = { MOVE_VERB: 0, LINE_VERB: 1, CLOSE_VERB: 5, Path: { MakeFromCmds: c => ({ c: [...c], delete() {} }) } };
            let far = 0, high = [1e9, -1e9];
            const canvas = { drawPath(p) { for (let i = 0; i < p.c.length;) { if (p.c[i] === 5) { i++; continue; } far = Math.max(far, p.c[i + 1]); high = [Math.min(high[0], p.c[i + 2]), Math.max(high[1], p.c[i + 2])]; i += 3; } } };
            {{bar}}
            lightbarSk(canvas);
            process.stdout.write(JSON.stringify({ far, k: (high[1] - high[0]) / 18 }));
            """)).RootElement;
        Assert.That(r.GetProperty("k").GetDouble(), Is.EqualTo(most).Within(most < 1 ? 0.2 : 0.01));
        if (most < 1) Assert.That(r.GetProperty("far").GetDouble(), Is.LessThan(583), "a cell lies in the gauge");
    }

    // placeCorner on the screen given, and what the three things then lie over.
    private static JsonElement Place(string screen) => JsonDocument.Parse(Node(screen + """

        const uiZoom = 1, innerHeight = vh, px = s => (String(s).match(/-?[\d.]+px/g) || []).reduce((a, v) => a + parseFloat(v), 0);
        const rect = (l, t, r, b) => ({ left: l, top: t, right: r, bottom: b, width: r - l, height: b - t });
        const fixed = r => ({ style: {}, rect: () => rect(...r) });
        // Placed from the bottom-right corner: its size and its own right and bottom (map-side.css).
        const corner = (w, h, right, bottom) => ({ style: { right: '', bottom: '' }, rect() {
          const r = vw - (this.style.right ? px(this.style.right) : right), b = vh - (this.style.bottom ? px(this.style.bottom) : bottom); return rect(r - w, b - h, r, b); } });
        const clock = corner(79, 22, 16, 16), lowerright = corner(168, 226, 14, 72);
        const rollgauge = { rect() { const r = lowerright.rect(); return rect(r.right + 32 - 200, r.top, r.right + 32, r.top + 80); } };
        const campad = { rect() { const r = lowerright.rect(); return rect(r.right - 136, r.bottom - 136, r.right, r.bottom); } };
        const el = { rightnav: fixed(NAV), lowerright, clock, bottomstack: { children: BARS.map(fixed) }, rollgauge };
        const document = { getElementById: id => el[id] };
        const zoomRect = e => e.rect(), placeBottomNav = () => {};

        """ + Part("skia-setup.js", @"\nlet besideHud = .*?\nfunction placeCorner\(\) \{.*?\n\}\n") + """

        placeCorner();
        const gauge = besideHud[1];
        const things = { clock: clock.rect(), campad: campad.rect(), gauge: rect(gauge.left, gauge.top, gauge.left + 124, gauge.top + 59) };
        const under = { nav: rect(...NAV), ...Object.fromEntries(BARS.map((b, i) => ['bar' + i, rect(...b)])), ...things };
        const over = [];
        for (const a in things) for (const b in under) { const p = things[a], q = under[b];
          if (a !== b && q.height > 0 && p.left < q.right && p.right > q.left && p.top < q.bottom && p.bottom > q.top) over.push(a + ' on ' + b); }
        process.stdout.write(JSON.stringify({ over: over.join(), gaugeTop: gauge.top, styles: [clock.style.right, clock.style.bottom, lowerright.style.right, lowerright.style.bottom].join('|') }));
        """)).RootElement;

    private static string Part(string file, string pattern)
    {
        var m = Regex.Match(File.ReadAllText(Path.Combine(WwwRoot(), "js", file)).Replace("\r\n", "\n"), pattern, RegexOptions.Singleline);
        Assert.That(m.Success, pattern + " in js/" + file);
        return m.Value;
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-corner-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script);
        try
        {
            var start = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(path);
            Process p;
            try { p = Process.Start(start)!; }
            catch (System.ComponentModel.Win32Exception) { Assert.Ignore("node is not installed"); throw; }
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEnd();
            Assert.That(p.WaitForExit(30_000), Is.True, "node did not finish");
            Assert.That(p.ExitCode, Is.Zero, stderr);
            return stdout.Result;
        }
        finally { File.Delete(path); }
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the repo root (AgOpenWeb.sln) above the test's folder");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
