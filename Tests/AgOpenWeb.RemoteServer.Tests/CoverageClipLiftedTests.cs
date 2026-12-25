// AgOpenWeb
// Copyright (C) 2024-2026 AgOpenWeb Contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using NUnit.Framework;

namespace AgOpenWeb.RemoteServer.Tests;

/// <summary>
/// The clip along the painted area's edge is for the painted area only (<c>drawCoverageSk</c> in js/map-layers.js, run
/// in node on a canvas that keeps its clips as Skia does). Left on, it cut strips out of the tractor, the tool and the
/// lines drawn after it.
/// </summary>
[TestFixture]
public class CoverageClipLiftedTests
{
    [TestCase("return true;", TestName = "Drawn by the shader")]
    [TestCase("return false;", TestName = "Drawn as an image")]
    [TestCase("throw new Error('gone');", TestName = "The drawing fails")]
    public void What_is_drawn_after_the_painted_area_is_not_clipped(string sharp)
    {
        var js = File.ReadAllText(Path.Combine(ImageBehindCameraTests.WwwRoot(), "js", "map-layers.js")).Replace("\r\n", "\n");
        var draw = Regex.Match(js, @"\nfunction drawCoverageSk\(canvas\) \{.*?\n\}\n", RegexOptions.Singleline);
        Assert.That(draw.Success, "drawCoverageSk in js/map-layers.js");
        var result = ImageBehindCameraTests.Node($$"""
            const RENDER_DELAY = 0, COV_REBUILD_MS = 0, CK = { FilterMode: {}, MipmapMode: {} };
            const cov = { skImg: {}, pending: [], cellSize: 1, originE: 0, originN: 0, width: 10, height: 10 };
            // A state holds the clips set in it and under it; restoring to a level drops the states above that.
            const canvas = { states: [['screen']], clips() { return this.states.at(-1).join(); },
              save() { this.states.push([...this.states.at(-1)]); return this.states.length - 1; },
              getSaveCount() { return this.states.length; }, restoreToCount(n) { this.states.length = Math.min(this.states.length, n); } };
            let during = '';
            function clipOutsideCoverageEdges(c) { c.states.at(-1).push('edge'); }
            function drawCoverageSharpSk(c) { during = c.clips(); {{sharp}} }
            function drawImageWorldSk() {}
            canvas.save();
            {{draw.Value}}
            try { drawCoverageSk(canvas); } catch (e) { if (e.message !== 'gone') throw e; }
            process.stdout.write(during + ' then ' + canvas.clips() + ' at ' + canvas.states.length);
            """);
        Assert.That(result, Is.EqualTo("screen,edge then screen at 2"));
    }
}
