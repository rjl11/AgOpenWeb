// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;
using SkiaSharp;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The tool's sections and the hitch are drawn as triangles, never as paths (<c>toolFootprintSk</c> in
/// js/map-layers.js, <c>drawHitchSk</c> and <c>meshBox</c> in js/map-draw.js, run in node on a CanvasKit stand-in).
/// A small anti-aliased path made anew each frame goes into Skia's atlas for good; tilted, 24 a frame filled it, and
/// on a small GPU (Vivante GC2000) CanvasKit then hung in it: the page froze after a few minutes of work.
/// </summary>
[TestFixture]
public class ToolMeshTests
{
    private const int W = 400, H = 300;
    private const string Tool = "const tool = { e: 0, n: 12, heading: 0.4 }; scene = { toolSections: [0, 1, 2, 3].map(i => ({ left: i * 1.5 - 3, right: i * 1.5 - 1.5 })) }; tick = { sections: [1, 2, 0, 5] };";

    [TestCase(false)]
    [TestCase(true)]
    public void The_sections_are_one_mesh_and_no_path(bool tilted)
    {
        var r = Run(tilted, Tool + "toolFootprintSk(canvas);");
        Assert.Multiple(() =>
        {
            Assert.That(r.Paths, Is.Zero, "no path");
            Assert.That(r.Meshes, Has.Count.EqualTo(1), "one call");
            Assert.That(r.Alive, Is.Zero, "the mesh is deleted");
        });
    }

    [TestCase(1, 1, TestName = "The_mounted_hitch_is_one_mesh_and_no_path")]
    [TestCase(3, 1, TestName = "The_trailed_hitch_is_one_mesh_and_no_path")]
    public void The_hitch_is_one_mesh_and_no_path(int type, int meshes)
    {
        var r = Run(true, "const tool = { e: 0, n: 12, heading: 0 }; pose = { e: 0.2, n: 15, heading: 0 }; config = { vehicle: { trackWidth: 1.9, wheelbase: 2.5 }, tool: { type: "
            + type + " } }; tick = { hitchE: 0.1, hitchN: 14 }; drawHitchSk(canvas);");
        Assert.That((r.Paths, r.Meshes.Count, r.Alive), Is.EqualTo((0, meshes, 0)));
    }

    [Test]
    public void Sections_behind_the_camera_are_left_out()
    {
        var r = Run(true, Tool.Replace("n: 12", "n: -60") + "toolFootprintSk(canvas);");
        Assert.That((r.Paths, r.Meshes.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>The picture is the one the filled and stroked paths gave: drawn in Skia both ways, from above and tilted.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void The_mesh_draws_the_picture_the_paths_drew(bool tilted)
    {
        var r = Run(tilted, Tool + "toolFootprintSk(canvas);");
        using var mesh = Picture(c =>
        {
            var m = r.Meshes[0];
            using var v = SKVertices.CreateCopy(SKVertexMode.Triangles, m.Pos, null, m.Col.Select(x => new SKColor(x)).ToArray(), m.Idx);
            using var sh = SKShader.CreateColor(SKColors.White);
            using var p = new SKPaint { Shader = sh };
            c.DrawVertices(v, SKBlendMode.Modulate, p);
        });
        using var paths = Picture(c =>
        {
            using var line = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, IsAntialias = true, Color = SKColors.Black };
            foreach (var (q, i) in r.Quads.Select((q, i) => (q, i)))
            {
                using var path = new SKPath();
                path.AddPoly(q, close: true);
                using var fill = new SKPaint { IsAntialias = true, Color = new SKColor(r.Fills[i]) };
                c.DrawPath(path, fill);
                c.DrawPath(path, line);
            }
        });
        int drawn = 0, off = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                SKColor a = mesh.GetPixel(x, y), b = paths.GetPixel(x, y);
                if (a.Alpha == 0 && b.Alpha == 0) continue;
                drawn++;
                int d = new[] { a.Red * a.Alpha - b.Red * b.Alpha, a.Green * a.Alpha - b.Green * b.Alpha, a.Blue * a.Alpha - b.Blue * b.Alpha, (a.Alpha - b.Alpha) * 255 }.Max(Math.Abs) / 255;
                if (d > 80) off++;
            }
        TestContext.Out.WriteLine($"drawn {drawn} px, {off} off by more than 80 of 255");
        Assert.Multiple(() =>
        {
            Assert.That(r.Quads, Has.Count.EqualTo(4));
            Assert.That(drawn, Is.GreaterThan(500));
            Assert.That(off, Is.LessThan(drawn * 0.04), "the same picture but for a few edge pixels");
        });
    }

    private static SKBitmap Picture(Action<SKCanvas> draw)
    {
        var bmp = new SKBitmap(new SKImageInfo(W, H, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        draw(canvas);
        canvas.Flush();
        return bmp;
    }

    private sealed record Mesh(SKPoint[] Pos, uint[] Col, ushort[] Idx);
    private sealed record Drawn(int Paths, List<Mesh> Meshes, int Alive, List<SKPoint[]> Quads, uint[] Fills);

    private static Drawn Run(bool tilted, string body)
    {
        var root = WwwRoot();
        string Js(string file) => File.ReadAllText(Path.Combine(root, "js", file)).Replace("\r\n", "\n");
        string Part(string file, string pattern)
        {
            var m = Regex.Match(Js(file), pattern, RegexOptions.Singleline);
            Assert.That(m.Success, pattern + " in js/" + file);
            return m.Value;
        }
        string Function(string file, string name) => Part(file, @"\nfunction " + name + @"\(.*?\n\}\n");
        double s = Math.Sin(Math.PI / 3), c = Math.Cos(Math.PI / 3);
        double[] m = tilted
            ? [340, W / 2.0 * s, 0, W / 2.0 * 15 * c, 0, -340 * c + H / 2.0 * s, 0, 340 * 15 * s + H / 2.0 * 15 * c, 0, 0, 1, 0, 0, s, 0, 15 * c]
            : [12.5, 0, 0, W / 2.0, 0, -12.5, 0, H, 0, 0, 1, 0, 0, 0, 0, 1];
        var script = $$"""
            const perspM = [{{string.Join(", ", m.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))}}], dpr = 1;
            let camE = 0, camN = 0, scene = null, tick = null, config = null, pose = null, paths = 0, alive = 0;
            const meshes = [], quads = [], fills = [];
            const w2s = (e, n) => { const M = perspM, w = pw(e, n); return [(M[0] * e + M[1] * n + M[3]) / w, (M[4] * e + M[5] * n + M[7]) / w]; };
            const CK = {
              Paint: class { setShader() {} }, Shader: { MakeColor: () => ({}) }, Color: (...a) => a, ColorSpace: {}, VertexMode: {}, BlendMode: {},
              Path: { MakeFromCmds() { paths++; return { delete() {} }; } },
              MakeVertices(mode, pos, tex, col, idx) { alive++; return { pos: [...pos], col: [...col], idx: [...idx], delete() { alive--; } }; } };
            const canvas = { drawPath() { paths++; }, drawVertices(v) { meshes.push({ pos: v.pos, col: v.col, idx: v.idx }); } };
            const renderTool = () => tool, renderPose = () => pose;
            const SKP = { sectionFill: [0xD9F23333, 0xE6F7F700, 0xD900F200, 0xD900DEDE, 0xE6FFA500, 0x80969696] };
            {{Function("projection.js", "pw")}}
            {{Function("projection.js", "clipNear")}}
            {{Part("map-draw.js", @"\nconst HITCH_ARGB = .*?\n")}}
            {{string.Concat(new[] { "newMesh", "meshLine", "drawMeshSk" }.Select(n => Part("map-draw.js", @"\nfunction " + n + @"\([^\n]*\{(?:[^\n]*\}\n|.*?\n\}\n)")))}}
            {{Function("map-draw.js", "meshBox").Replace("function meshBox(", "function meshBox0(")}}
            function meshBox(m, q, fill, line, width) { if (width) { quads.push(q); fills.push(fill); } meshBox0(m, q, fill, line, width); }
            {{Function("map-draw.js", "drawHitchSk")}}
            {{Function("map-layers.js", "toolFootprintSk")}}
            {{body}}
            process.stdout.write(JSON.stringify({ paths, alive, meshes, quads, fills }));
            """;
        using var doc = JsonDocument.Parse(Node(script));
        var o = doc.RootElement;
        static SKPoint[] Points(IEnumerable<float> v) => v.Chunk(2).Select(p => new SKPoint(p[0], p[1])).ToArray();
        return new Drawn(o.GetProperty("paths").GetInt32(),
            o.GetProperty("meshes").EnumerateArray().Select(x => new Mesh(
                Points(x.GetProperty("pos").EnumerateArray().Select(v => (float)v.GetDouble())),
                x.GetProperty("col").EnumerateArray().Select(v => v.GetUInt32()).ToArray(),
                x.GetProperty("idx").EnumerateArray().Select(v => v.GetUInt16()).ToArray())).ToList(),
            o.GetProperty("alive").GetInt32(),
            o.GetProperty("quads").EnumerateArray().Select(q => Points(q.EnumerateArray().SelectMany(p => p.EnumerateArray()).Select(v => (float)v.GetDouble()))).ToList(),
            o.GetProperty("fills").EnumerateArray().Select(v => v.GetUInt32()).ToArray());
    }

    private static string Node(string script)
    {
        var path = Path.Combine(Path.GetTempPath(), "aow-tool-mesh-" + Guid.NewGuid().ToString("N") + ".js");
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
