// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The buttons and the knob of a cab terminal (the last part of js/map-input.js, run in node): only with ?hwkeys, and
/// none of them sends a command that steers or works a section.
/// </summary>
[TestFixture]
public class HardwareKeysPageTests
{
    [TestCase("key('PowerOff')", "taken display.toggleTheme", TestName = "Day_night_switches_the_colours")]
    [TestCase("key('PowerOff', { repeat: true })", "taken", TestName = "A_button_held_does_it_once")]
    [TestCase("key('ContextMenu')", "taken press:ln-filemenu", TestName = "Menu_opens_the_menu")]
    [TestCase("key('ContextMenu'); key('ContextMenu')", "taken press:ln-filemenutaken press:ln-filemenu", TestName = "Menu_pressed_twice_presses_twice")]
    [TestCase("key('Enter')", "taken", TestName = "Ok_with_no_question_does_nothing")]
    [TestCase("dialog = ['dlg-ok', 'dlg-cancel']; key('Enter')", "taken press:dlg-ok", TestName = "Ok_confirms_a_dialog")]
    [TestCase("dialog = ['dlg-ok', 'dlg-ok']; key('Enter')", "taken", TestName = "Ok_leaves_a_dialog_with_two_answers")]
    [TestCase("prompt = true; key('Enter')", "taken answer:true", TestName = "Ok_answers_the_host")]
    [TestCase("prompt = true; key('BrowserBack')", "taken answer:false", TestName = "Back_answers_the_host_no")]
    [TestCase("typing = true; key('Enter')", "left", TestName = "Ok_while_typing_goes_to_the_field")]
    [TestCase("dialog = ['dlg-ok', 'dlg-cancel']; key('BrowserBack')", "taken press:dlg-cancel", TestName = "Back_cancels_a_dialog")]
    [TestCase("panel = true; key('BrowserBack')", "taken closed", TestName = "Back_closes_a_panel")]
    [TestCase("abFlow = 'straight'; key('BrowserBack')", "taken esc", TestName = "Back_leaves_a_line_being_drawn")]
    [TestCase("key('BrowserBack')", "taken", TestName = "Back_with_nothing_open_does_nothing")]
    [TestCase("panel = true; cameraMode = 2; key('Home'); out(' mode' + cameraMode + ' ' + camE)", "taken closed mode1 5", TestName = "Home_closes_a_panel_and_follows_the_tractor")]
    [TestCase("key('a')", "left", TestName = "Another_key_is_left_alone")]
    public void A_button(string press, string does)
    {
        Assert.That(Run(press, "?hwkeys"), Is.EqualTo(does));
    }

    [Test]
    public void Without_hwkeys_nothing_is_taken()
    {
        Assert.That(Run("for (const k of ['PowerOff', 'Enter', 'BrowserBack', 'Home', 'ContextMenu']) key(k); wheel(40)", ""),
            Is.EqualTo("leftleftleftleftleftleft"));
    }

    [TestCase("wheel(40)", "left", TestName = "The_knob_with_no_panel_zooms_as_the_wheel")]
    [TestCase("panel = true; wheel(40); out(' ' + panelEl.scrollTop)", "taken 60", TestName = "The_knob_scrolls_an_open_panel")]
    [TestCase("panel = true; _fingers = 1; wheel(40); out(' ' + panelEl.scrollTop)", "left 0", TestName = "A_finger_scrolls_as_before")]
    public void The_knob(string turn, string does)
    {
        Assert.That(Run(turn, "?hwkeys"), Is.EqualTo(does));
    }

    private static string Run(string body, string search)
    {
        var js = File.ReadAllText(Path.Combine(WwwRoot(), "js", "map-input.js")).Replace("\r\n", "\n");
        var part = Regex.Match(js, @"\n// ---- a terminal's own buttons and knob \(\?hwkeys\) ----\n.*$", RegexOptions.Singleline);
        Assert.That(part.Success, "the hardware keys in js/map-input.js");
        return Node("const location = { search: '" + search + "' };" + """

            const on = {}, addEventListener = (t, f) => (on[t] = on[t] || []).push(f), out = v => process.stdout.write(String(v));
            const say = v => { said.push(v); }; let said = [];
            let down = false, dialog = null, prompt = false, panel = false, typing = false, _fingers = 0, cameraMode = 0, camE = 0, camN = 0;
            let satBnd = null, abFlow = null, hlFlow = null, editSession = null, mapTap = null;
            const cls = is => ({ contains: () => is() });
            const node = name => ({ offsetParent: {}, dispatchEvent(e) { if (e.type === 'pointerup') { down = false; return; } if (down) return; down = true; say('press:' + name); } });
            const HP = { root: { classList: cls(() => prompt) }, cancel: { hidden: false } };
            const answerHostPrompt = yes => { say('answer:' + yes); prompt = false; };
            const pick = q => (dialog || []).filter(n => q.endsWith('.' + n)).map(node);
            const dialogHost = { classList: cls(() => !!dialog), querySelector: q => pick(q)[0] || null, querySelectorAll: pick };
            const isTyping = () => typing, hideKeyboard = () => { typing = false; }, renderPose = () => ({ e: 5, n: 6 });
            const bnFlags = { classList: cls(() => false) }, bnAb = bnFlags, bnToggleFly = () => {};
            const LN_NAV_PANELS = ['p'], lnCloseAll = () => { say('closed'); panel = false; };
            const panelEl = { scrollTop: 0, scrollHeight: 500, clientHeight: 100, querySelectorAll: () => [], classList: cls(() => panel) };
            const document = { getElementById: id => id === 'p' ? panelEl : node(id), querySelector: () => panel ? panelEl : null };
            const getComputedStyle = () => ({ overflowY: 'auto' }), transport = { send: say };
            class PointerEvent { constructor(t) { this.type = t; } } class KeyboardEvent { constructor(t, o) { this.key = o.key; } }
            const dispatchEvent = e => { if (e.key === 'Escape') { say('esc'); abFlow = null; } };
            const fire = (t, e) => { let taken = false; said = []; for (const f of on[t] || []) f({ ...e, preventDefault() { taken = true; }, stopImmediatePropagation() {} }); out([taken ? 'taken' : 'left', ...said].join(' ')); };
            const key = (k, o) => fire('keydown', { key: k, ...o }), wheel = d => fire('wheel', { deltaY: d });
            """ + part.Value + body);
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-hwkeys-" + Guid.NewGuid().ToString("N") + ".js");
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
