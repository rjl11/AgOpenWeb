// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// A finger drawn over the map pans it and doesn't zoom it (the wheel and touch handlers of js/map-input.js, run in
/// node). WPE WebKit sends wheel events too for a finger whose touch the page leaves alone: on a kiosk terminal every
/// pan zoomed the map as a scroll wheel does.
/// </summary>
[TestFixture]
public class FingerDragPageTests
{
    [TestCase("fire('touchmove', { touches: [1], target: ckcv })", "claimed", TestName = "A_finger_on_the_map_is_claimed")]
    [TestCase("fire('touchmove', { touches: [1], target: panel })", "left", TestName = "A_finger_on_a_panel_is_left_to_scroll_it")]
    [TestCase("fire('touchmove', { touches: [1, 2], target: panel })", "claimed", TestName = "Two_fingers_on_a_panel_are_claimed")]
    public void Who_gets_the_finger(string touch, string who)
    {
        Assert.That(Run($"out({touch} ? 'claimed' : 'left');"), Is.EqualTo(who));
    }

    [Test]
    public void A_finger_drawn_over_a_bar_does_not_zoom_the_map_and_a_wheel_still_does()
    {
        Assert.That(Run("""
            fire('touchstart', { touches: [1], target: bar }); fire('wheel', { target: bar, deltaY: 24 }); out(pxPerM);
            fire('touchend', { touches: [], target: bar }); fire('wheel', { target: bar, deltaY: -24 }); out(' ' + pxPerM.toFixed(1));
            fire('touchstart', { touches: [1], target: bar }); fire('touchcancel', { touches: [], target: bar }); fire('wheel', { target: ckcv, deltaY: 24 }); out(' ' + pxPerM.toFixed(1));
            """), Is.EqualTo("10 11.0 9.9"));
    }

    [Test]
    public void A_finger_drawn_over_a_panel_that_can_scroll_scrolls_it()
    {
        Assert.That(Run("fire('touchstart', { touches: [1], target: panel }); out(fire('wheel', { target: panel, deltaY: 24 }) ? 'taken' : 'scrolls'); out(' ' + pxPerM);"),
            Is.EqualTo("scrolls 10"));
    }

    // The page's handlers from the wheel's to the touchmove's; fire() says whether the event's default was prevented.
    private static string Run(string body)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-input.js")).Replace("\r\n", "\n");
        var part = Regex.Match(js, @"\nfunction wheelScrollsPanel\(e\) \{.*?\naddEventListener\('touchmove'[^\n]*\n", RegexOptions.Singleline);
        Assert.That(part.Success, "the wheel and touch handlers in js/map-input.js");
        return Node("""
            const on = {}, addEventListener = (t, f) => (on[t] = on[t] || []).push(f);
            const document = { body: {} }, getComputedStyle = el => ({ overflowY: el.scrolls ? 'auto' : 'visible' });
            const el = (scrolls) => ({ nodeType: 1, scrolls, scrollHeight: 500, clientHeight: 100, parentElement: document.body });
            const ckcv = el(false), bar = el(false), panel = el(true);
            let pxPerM = 10;
            const fire = (t, e) => { let taken = false; for (const f of on[t] || []) f({ ...e, preventDefault() { taken = true; } }); return taken; };
            const out = v => process.stdout.write(String(v));
            """ + part.Value + body);
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-finger-" + Guid.NewGuid().ToString("N") + ".js");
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
