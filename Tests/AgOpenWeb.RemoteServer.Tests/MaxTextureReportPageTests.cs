// AgOpenWeb
// Copyright (C) 2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The page tells the host the largest texture its GPU holds, and the host keeps the coverage grid
/// within it. The page sent it once and took it as received, but the host drops a command from a
/// screen whose control has lapsed: on a slow terminal, loading CanvasKit held the page up past the
/// 1.5 s deadman, the limit was dropped, and the grid stayed at 5000 x 5000. A restarted host never
/// heard it either. The functions of <c>js/alerts.js</c> and <c>js/control.js</c> are run in node
/// against a host that drops what the real one drops.
/// </summary>
[TestFixture]
public class MaxTextureReportPageTests
{
    [Test]
    public void The_limit_is_applied_when_control_is_held()
        => Assert.That(Run("grant(); gpuReady(); report();"), Is.EqualTo("limit=1024 grid=1000"));

    [Test]
    public void A_limit_sent_after_the_deadman_tripped_is_sent_again_with_control()
        // The host has revoked control, the page has not read that frame yet when it reports.
        => Assert.That(Run("grant(); hostRevokes(); gpuReady(); pageHearsControl(); grant(); report();"),
            Is.EqualTo("limit=1024 grid=1000"));

    [Test]
    public void A_restarted_host_is_told_again()
        => Assert.That(Run("grant(); gpuReady(); hostRestarts(); pageHearsControl(); grant(); report();"),
            Is.EqualTo("limit=1024 grid=1000"));

    [Test]
    public void A_limit_lost_without_losing_control_is_sent_again_while_the_grid_is_too_big()
        // Presence lapsed but came back before the host's sweep: dropped, and control never changed.
        => Assert.That(Run("grant(); fresh = false; gpuReady(); fresh = true; tick(); report();"),
            Is.EqualTo("limit=1024 grid=1000"));

    [Test]
    public void Nothing_more_is_sent_once_the_grid_fits()
        => Assert.That(Run("grant(); gpuReady(); const n = sent; tick(); tick(); updateControlUi(); out(sent - n);"),
            Is.EqualTo("0"));

    [Test]
    public void An_observer_and_a_page_without_a_gpu_limit_send_nothing()
        => Assert.That(Run("gpuReady(); tick(); maxTextureSide = 0; grant(); tick(); out(sent);"), Is.EqualTo("0"));

    private static string Run(string body)
    {
        var script = new StringBuilder("""
            // The page's globals the two functions read.
            let iHoldControl = false, wasObserver = false, myClientId = 'me';
            let lastControl = { held: false, holderId: '' };
            let cov = { width: 5000, height: 5001 };
            const document = { getElementById: () => ({ classList: { contains: () => false } }) };
            const applyMobileQualityCap = () => {}, renderRole = () => {};
            const timers = [];
            const setInterval = fn => timers.push(fn);
            const tick = () => timers.forEach(fn => fn());
            // The host: a command counts only from a fresh holder (WebSocketHub.Dispatch).
            let holder = '', fresh = false, limit = 0, sent = 0;
            const transport = { send(cmd) {
              const [id, arg] = cmd.split('|');
              if (id !== 'display.maxTexture') return;
              sent++;
              if (holder !== myClientId || !fresh) return;
              limit = +arg; cov = { width: 1000, height: 1000 };
            } };
            const pageHearsControl = () => { lastControl = { held: !!holder, holderId: holder }; updateControlUi(); };
            const grant = () => { holder = myClientId; fresh = true; pageHearsControl(); };
            const hostRevokes = () => { holder = ''; fresh = false; };
            const hostRestarts = () => { hostRevokes(); limit = 0; cov = { width: 5000, height: 5001 }; };
            const gpuReady = () => { maxTextureSide = 1024; reportMaxTexture(); };
            const out = v => process.stdout.write(String(v));
            const report = () => out(`limit=${limit} grid=${cov.width}`);

            """);
        script.AppendLine(Part("alerts.js", @"\nconst MAX_TEXTURE_RETRY_MS.*?\nsetInterval\(checkCoverageFitsTexture, MAX_TEXTURE_RETRY_MS\);"));
        script.AppendLine(Part("control.js", @"\nfunction updateControlUi\(\) \{.*?\n\}"));
        script.AppendLine(body);
        var path = Path.Combine(Path.GetTempPath(), "aow-maxtexture-" + Guid.NewGuid().ToString("N") + ".js");
        File.WriteAllText(path, script.ToString());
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

    /// <summary>A piece of a page script, as it is written there.</summary>
    private static string Part(string file, string pattern)
    {
        var m = Regex.Match(File.ReadAllText(Path.Combine(WwwRoot(), "js", file)), pattern, RegexOptions.Singleline);
        Assert.That(m.Success, Is.True, pattern + " is in js/" + file);
        return m.Value;
    }

    private static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "Could not locate repo root (AgOpenWeb.sln) from test base dir.");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
