// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// An image on the ground (painted area, imagery, ground texture) that goes behind the tilted camera is cut before
/// it is drawn (<c>groundCut</c>, <c>drawImageWorldSk</c> and <c>drawGroundTextureSk</c> as written in
/// js/map-draw.js, run in node on a CanvasKit stand-in). Left to the GPU, a corner lands almost infinitely far off the screen, and a small one (Vivante GC2000)
/// samples the image in the wrong places: the ground texture jumped, imagery was smeared and the painted area gone.
/// </summary>
[TestFixture]
public class ImageBehindCameraTests
{
    // A 500 x 500 m image of 1000 x 1000 px round the camera, on an 800 x 480 screen at 6.4 px/m.
    private const string Image = "const E0 = 1000, N0 = 2000, E1 = 1500, N1 = 2500; camE = 1260; camN = 2240;\n";

    [Test]
    public void From_above_the_image_is_drawn_whole()
    {
        var r = Run(0, 0, Image + "drawImageWorldSk(canvas, img, E0, N0, E1, N1, 'linear'); out(log.join() + ' alive=' + alive + ' saves=' + canvas.saves);");
        Assert.That(r, Is.EqualTo("image alive=0 saves=1"));
    }

    [Test]
    public void Tilted_but_all_in_front_of_the_camera_the_image_is_drawn_whole()
    {
        var r = Run(60, 0, "camE = 0; camN = 0; drawImageWorldSk(canvas, img, -5, 10, 5, 20, 'linear'); out(log.join() + ' alive=' + alive);");
        Assert.That(r, Is.EqualTo("image alive=0"));
    }

    [TestCase(30, 0)]
    [TestCase(60, 0)]
    [TestCase(65, 40)]
    [TestCase(60, 200)]
    public void Partly_behind_the_camera_all_of_it_on_the_screen_is_drawn_and_no_corner_is_far_off(double tilt, double turn)
    {
        var r = JsonDocument.Parse(Run(tilt, turn, Image + """
            drawImageWorldSk(canvas, img, E0, N0, E1, N1, 'linear');
            // Image px back to the ground, and the ground to the screen.
            const pts = canvas.path.pts.map(([x, y]) => [E0 + x / 2, N1 - y / 2]);
            const px = ([e, n]) => { const M = perspM, w = pw(e, n), a = e - camE, b = n - camN; return [(M[0] * a + M[1] * b + M[3]) / w, (M[4] * a + M[5] * b + M[7]) / w, w]; };
            const at = pts.map(px);
            const inside = (e, n) => { let s = 0; for (let i = 0; i < pts.length; i++) { const [a, b] = pts[i], [c, d] = pts[(i + 1) % pts.length];
              const x = (c - a) * (n - b) - (d - b) * (e - a); if (Math.abs(x) < 1e-6) continue; if (s && Math.sign(x) !== s) return false; s = Math.sign(x); } return true; };
            let shown = 0, missing = 0;
            for (let e = E0 + 1; e < E1; e += 2) for (let n = N0 + 1; n < N1; n += 2) {
              const [x, y, w] = px([e, n]);
              if (w >= 1 && x >= 0 && x <= vw && y >= 0 && y <= vh) { shown++; if (!inside(e, n)) missing++; }
            }
            out(JSON.stringify({ how: log.join(), alive, saves: canvas.saves, shown, missing, least: Math.min(...at.map(p => p[2])),
              far: Math.max(...at.map(p => Math.max(-p[0], p[0] - vw, -p[1], p[1] - vh))) }));
            """)).RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(r.GetProperty("how").GetString(), Is.EqualTo("path clamp,clamp,linear,mips"), "drawn through the cut, with the image's own sampling");
            Assert.That(r.GetProperty("shown").GetInt32(), Is.GreaterThan(100), "the view shows the image");
            Assert.That(r.GetProperty("missing").GetInt32(), Is.Zero, "ground on the screen is left out");
            Assert.That(r.GetProperty("least").GetDouble(), Is.GreaterThanOrEqualTo(1 - 1e-6), "a corner is behind the near plane");
            Assert.That(r.GetProperty("far").GetDouble(), Is.LessThan(2.01), "a corner is far off the screen");
            Assert.That(r.GetProperty("alive").GetInt32(), Is.Zero, "the path and the shader are deleted");
            Assert.That(r.GetProperty("saves").GetInt32(), Is.EqualTo(1), "the canvas is put back");
        });
    }

    [Test]
    public void The_ground_texture_is_drawn_whole_from_above_and_cut_to_the_screen_tilted()
    {
        // The shader stays for the next frame (one alive); the path is camera-relative and deleted.
        const string where = "camE = 123456.7; camN = 7654.3; drawGroundTextureSk(canvas); ";
        Assert.That(Run(0, 0, where + "out(log.join() + ' alive=' + alive);"), Is.EqualTo("rect -300,-300,300,300 alive=1"));
        var r = JsonDocument.Parse(Run(60, 30, where + """
            const at = canvas.path.pts.map(([a, b]) => { const M = perspM, w = M[12] * a + M[13] * b + M[15]; return [(M[0] * a + M[1] * b + M[3]) / w, (M[4] * a + M[5] * b + M[7]) / w, w]; });
            out(JSON.stringify({ how: log.join().split(',').slice(0, 2).join(), alive, saves: canvas.saves, least: Math.min(...at.map(p => p[2])),
              far: Math.max(...at.map(p => Math.max(-p[0], p[0] - vw, -p[1], p[1] - vh))),
              foot: [0, vw].map(x => Math.min(...at.map(p => Math.hypot(p[0] - x, p[1] - vh)))) }));
            """)).RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(r.GetProperty("how").GetString(), Is.EqualTo("path repeat,repeat"));
            Assert.That(r.GetProperty("least").GetDouble(), Is.GreaterThanOrEqualTo(1 - 1e-6), "a corner is behind the near plane");
            Assert.That(r.GetProperty("far").GetDouble(), Is.LessThan(2.01), "a corner is far off the screen");
            foreach (var d in r.GetProperty("foot").EnumerateArray())
                Assert.That(d.GetDouble(), Is.LessThan(3), "the ground reaches the screen's lower corners");
            Assert.That(r.GetProperty("alive").GetInt32(), Is.EqualTo(1));
            Assert.That(r.GetProperty("saves").GetInt32(), Is.EqualTo(1));
        });
    }

    [Test]
    public void Wholly_behind_the_camera_nothing_is_drawn()
    {
        var r = Run(60, 0, "camE = 0; camN = 0; drawImageWorldSk(canvas, img, -50, -900, 50, -800, 'linear'); out('[' + log.join() + '] alive=' + alive);");
        Assert.That(r, Is.EqualTo("[] alive=0"));
    }

    private static string Run(double tiltDeg, double turnDeg, string body)
    {
        var root = WwwRoot();
        string Js(string file) => File.ReadAllText(Path.Combine(root, "js", file)).Replace("\r\n", "\n");
        string Function(string file, string name)
        {
            var m = Regex.Match(Js(file), @"\nfunction " + name + @"\(.*?\n\}\n", RegexOptions.Singleline);
            Assert.That(m.Success, name + " in js/" + file);
            return m.Value;
        }
        var consts = Regex.Match(Js("map-draw.js"), @"\nconst CUT_NEAR = .*?\n");
        Assert.That(consts.Success, "CUT_NEAR in js/map-draw.js");
        string N(double v) => v.ToString(CultureInfo.InvariantCulture);
        // The page's matrix (buildScreenMatrix) over the ground: turned, then tilted, then the pinhole.
        var script = $$"""
            const vw = 800, vh = 480; let camE = 0, camN = 0;
            const t = {{N(tiltDeg)}} * Math.PI / 180, r = {{N(turnDeg)}} * Math.PI / 180, f = 480 / (2 * Math.tan(0.35)), D = f / 6.4;
            const c = Math.cos(r), s = Math.sin(r), ct = Math.cos(t), st = Math.sin(t);
            const perspM = [f * c + 400 * s * st, -f * s + 400 * c * st, 0, 400 * D, -f * s * ct + 240 * s * st, -f * c * ct + 240 * c * st, 0, 240 * D, 0, 0, 1, 0, s * st, c * st, 0, D];
            let alive = 0; const log = [];
            const CK = { MOVE_VERB: 0, LINE_VERB: 1, CLOSE_VERB: 5, TileMode: { Clamp: 'clamp' }, FilterMode: { Linear: 'linear' }, MipmapMode: { Linear: 'mips', None: 'none' },
              Paint: class { setAntiAlias() {} setShader(s) { this.shader = s; } },
              Path: { MakeFromCmds(k) { alive++; const pts = []; for (let i = 0; k[i] !== 5; i += 3) pts.push([k[i + 1], k[i + 2]]); return { pts, delete() { alive--; } }; } } };
            const SKP = { ground: new CK.Paint() };
            CK.TileMode.Repeat = 'repeat'; CK.LTRBRect = (...a) => a;
            const config = { display: { fieldTextureVisible: true } }, pxPerM = 6.4;
            const mapIsDay = true, groundReadyDay = true;
            const img = { width: () => 1000, height: () => 1000, makeShaderOptions(...a) { alive++; return { how: a.join(), delete() { alive--; } }; } };
            const skGroundDay = img;
            const canvas = { saves: 1, save() { this.saves++; }, restore() { this.saves--; }, concat() {},
              drawImageOptions() { log.push('image'); }, drawRect(r) { log.push('rect ' + r.join()); }, drawPath(p, paint) { this.path = p; log.push('path ' + paint.shader.how); } };
            const out = v => process.stdout.write(String(v));

            """ + Function("projection.js", "pw") + Function("map-layers.js", "screenSidesOnGround") + consts.Value
            + Function("map-draw.js", "groundCut") + Function("map-draw.js", "cutPath") + Function("map-draw.js", "imageCutPath")
            + Function("map-draw.js", "drawImageWorldSk") + Function("map-draw.js", "drawGroundTextureSk") + body;
        return Node(script);
    }

    internal static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-image-cut-" + Guid.NewGuid().ToString("N") + ".js");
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

    internal static string WwwRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AgOpenWeb.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "the repo root (AgOpenWeb.sln) above the test's folder");
        return Path.Combine(dir!.FullName, "Shared", "AgOpenWeb.RemoteServer", "wwwroot");
    }
}
