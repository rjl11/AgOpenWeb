# Tilted map: ground and painted area drawn in the wrong place

Test results from 26 December 2026, on an ordinary Android tablet and with the simulator. They belong to the fix "cut what is
behind the tilted camera off before it is drawn" (`5200bbbd` on this branch).

## The fault

With the map tilted, the ground texture jumps and tears as the tractor drives, and **the painted area is drawn in the wrong place**: the
operator can see ground as done or not done where it isn't. Only the drawing was looked at, not the stored coverage.

The ground, the painted area and the aerial images are each drawn as one rect of hundreds of metres. Tilted, part of that rect is behind the
camera, and the GPU gets corners almost infinitely far off the screen. The fix (`groundCut()` in `js/map-draw.js`) cuts the rect at the near
plane and just past the sides of the screen before it is drawn.

It was first seen on a cab terminal with a small GPU (Vivante GC2000, WebGL 1). This test shows that it isn't only small GPUs.

## What was tested

| | |
|---|---|
| Tablet | Samsung Galaxy Tab A9 Wi-Fi (SM-X110), Android 16 |
| GPU | Mali-G57 MC2, WebGL 2, largest texture 8192 |
| Browser | Android WebView 157.0.8103.52 and 159.0.8154.107 |
| Page | 1006x601 CSS pixels, device pixel ratio 1.33 |
| AgOpenWeb | `develop` `bae9d66d`, a Debug build of the Android app |
| Field | simulator, 12 sections of 2 m, no boundary, no AB line |

"With the fix" is the same app with only this fix put into the running page. "Zoom" is the page's `pxPerM`, CSS pixels per metre.

## Results

**The ground alone, compared with where the texture should be by calculation.** 24 random positions and headings each, WebView 157:

| Tilt | Zoom | `develop`, wrong | With the fix, wrong |
|---|---|---|---|
| 0°, 20°, 30°, 45° | 4 | 0 of 24 each | 0 |
| 55° / 65° | 4 | 2 / 8 | 0 |
| 45° | 2 | 0 | 0 |
| 45° / 65° | 8 | 12 / 22 | 0 |
| 25° / 45° / 65° | 15 | 16 / 19 / 23 | 0 |

**Driving at 15 km/h, steering 3°, about 9 s each**, WebView 157. A jump: the ground doesn't match the frame before it, while the camera
moved normally:

| View | `develop` | With the fix |
|---|---|---|
| Tilt 55°, zoom 8 | 26 jumps in 207 frames | 0 in 196 |
| Tilt 45°, zoom 15 | 67 jumps in 231 frames | 0 in 227 |

**Every 5° of heading round one circle**, WebView 159. Views where `develop` differs from the fixed version by 3 % of the screen or more:

| View | Ground | Painted area |
|---|---|---|
| Tilt 45°, zoom 15 | 52 of 72 | 45 of 72 |
| Tilt 25°, zoom 15 | 44 of 72 | 34 of 72 |
| Tilt 45°, zoom 8 | 36 of 72 | 40 of 72 |

- **Heading:** `develop` is right near the diagonals (about 45°, 135°, 225° and 315°) and wrong between them. Close to the change, one
  picture holds both and looks torn, as at 65° and 209°.
- **Zoom matters as much as tilt.** Zoomed out it hardly shows, so a quick look from far away misses it.

Headings 65° (top) and 209° (bottom), the tractor parked in the same spot in each row. Left: `develop`. Middle: with this fix. Right: also
with the fix for the painted area's clip (`ea143161`), which makes no visible difference here.

![Tearing at headings 65 and 209](images/tilt-headings-65-209.png)

The same parked spot at tilt 45° (top) and 30° (bottom): `develop` on the left, with the fix on the right. Only the tilt changed, and in
`develop` the ground moved under the tractor.

![Ground at tilt 45 and 30](images/tilt-30-45.png)

## Try it yourself

1. Start the simulator in a test field, turn the sections on and drive a circle: 10 km/h, steering 3°.
2. Zoom in until the tractor is easy to see, and tilt the map to 45° with ▲ on the camera pad.
3. Watch the ground and the edge of the painted area through a whole circle.

The normal ground texture has little contrast. A Debug build of the Android app can be opened in `chrome://inspect`, and this in its console
puts 16 labelled squares of 12.5 m on the ground until the page is reloaded:

```js
{
  const c = document.createElement('canvas'); c.width = c.height = 1024;
  const x = c.getContext('2d'); x.translate(0, 1024); x.scale(1, -1);
  x.font = 'bold 130px sans-serif'; x.textAlign = 'center'; x.textBaseline = 'middle';
  for (let i = 0; i < 16; i++) {
    const e = (i % 4) * 256, n = (i >> 2) * 256;
    x.fillStyle = `hsl(${i * 137 % 360} 80% ${35 + i % 3 * 15}%)`; x.fillRect(e, n, 256, 256);
    x.lineWidth = 6; x.strokeStyle = '#000'; x.strokeRect(e, n, 256, 256);
    x.fillStyle = '#fff'; x.fillText('ABCD'[i % 4] + (4 - (i >> 2)), e + 128, n + 128);
  }
  skGroundDay = skGroundNight = CK.MakeImageFromCanvasImageSource(c);
}
```

## Not tested

- Aerial images on the tablet. They are drawn the same way.
- Speed: this was a Debug build.
- Other GPUs, apart from the cab terminal above and a Radeon, where the picture was right without the fix too.
