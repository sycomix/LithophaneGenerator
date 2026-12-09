<p align="center">
  <img src="docs/images/logo.png" alt="Lithophane Maker logo" width="128" height="128">
</p>

<h1 align="center">Lithophane Maker</h1>

A cross-platform desktop app that turns photos into **3D-printable lithophanes**. It exports watertight
STL files for flat panels, curved panels, cylinder lamps, hearts and domes. It can also generate a matching **light support**
base for an LED strip, a tea light or a lamp socket.

Built with C# / .NET 10 and [Avalonia UI](https://avaloniaui.net/). It runs on **Linux and Windows**, needs no
internet connection, and was inspired by [3dp.rocks/lithophane](https://3dp.rocks/lithophane/).

![Main window: image list and settings on the left, interactive 3D preview on the right](docs/images/main-window.png)

---

## Contents

- [Features](#features)
- [Screenshots](#screenshots)
- [Getting started](#getting-started)
- [Quick start](#quick-start)
- [Documentation](#documentation)
- [Project structure](#project-structure)
- [License](#license)

## Features

- **Many images at once**: add PNG, JPG, BMP, GIF, WEBP… with the button or by drag & drop. EXIF
  rotation is respected.
- **Image controls**: positive / negative, mirror, flip, repeat (tile) in X and Y, contrast (gamma), and
  90° rotation.
- **Six shapes**: flat, outer curve, inner curve, cylinder (lamp), heart and dome.
- **Custom STL import** (three modes): *silhouette* (revolve a vase/lampshade profile),
  *face relief* (project the photo onto one face of a bracket/plaque) and *wrap
  displacement* (displace a mesh along its normals). See [Custom STL modes](#custom-stl-modes).
- **Image pipeline**: crop, straighten, auto-levels, sharpening, dithering, luminance
  weights and alpha handling; **printability checks** before export.
- **Model controls**: maximum size, maximum and minimum thickness, border, mesh resolution, curve angle,
  and an optional stand.
- **Light support base**, generated to fit the lithophane:
  - a slot the lithophane slides into, with adjustable depth and clearance
  - an **LED strip / string** channel behind flat and curved panels, or a tray inside cylinders,
    hearts and domes
  - a **lamp** recess or through-hole, with presets for tea lights, LED pucks, E14 / E27 sockets and M10
    lamp tubes (or any custom size)
  - a cable hole plus a groove under the base, so the base still sits flat with the cable in place
- **Three export layouts**: separate files, one file with the parts side by side, or one file with the
  lithophane standing in its support (printed as a single piece).
- **Different infill for picture and base**: export **3MF** to keep the picture, the base and the stand
  as separate parts with their own slicer settings, or set a **base fill** below 100 % to hollow the
  base with a self-supporting lattice that stays light even in a plain STL sliced at 100 % infill.
- **Interactive 3D preview** (rotate, pan, zoom) that also draws the **light source** inside the
  support (LED strip, tea light, puck or bulb).
- **Backlit simulator**: pick the **light colour** (warm/cool white, colours or custom), its **power**
  and the **filament colour**; the preview computes how much light reaches each point of the wall
  from the actual light position and how much gets through the plastic (100 % infill).
- **Built-in help**: hover over any setting to get a short explanation with a sketch of what the
  parameter means.
- **10 languages**: English, 中文, हिन्दी, Español, العربية, Français, বাংলা, Português, Русский, اردو —
  the interface, messages and help sketches follow your system language, with a switcher in the
  toolbar (Arabic and Urdu lay the window out right-to-left).
- **Watertight binary STL or 3MF** export for the selected image, or for every image into a folder.
- **Projects (`.lipo`)** store all settings and **embed the images**, so a project still opens after the
  original files are moved.
- **Session restore**: the app reopens where you left off, including unsaved changes.

## Screenshots

### Backlit simulator

Turn on **Backlit view** to see how the print will look with a light behind it. Thin areas glow and
thick areas stay dark. Choose the light colour and power and the filament colour to match what you
will actually print and use.

![Backlit preview of a flat lithophane](docs/images/backlit.png)

![Light simulation: LED strip behind a panel, cool white at 250 %, red filament, blue light](docs/images/light-simulation.png)

*Top: an LED strip in a base behind a flat panel; cool white light at 250 %. Bottom: red filament with
a warm white tea light; white filament with a blue light at 200 %.*

When a light support is enabled, the preview also shows the light itself, and the simulation uses its
real position, so you can see how evenly an LED strip or a bulb lights the print.

![Light fixtures: tea light, E27 bulb, LED strip, and a tea light inside a cylinder](docs/images/light-fixtures.png)

### Shapes

| Flat (with stand) | Outer curve | Inner curve |
|:---:|:---:|:---:|
| ![Flat](docs/images/shape-flat.png) | ![Outer curve](docs/images/shape-outer-curve.png) | ![Inner curve](docs/images/shape-inner-curve.png) |
| **Cylinder (lamp)** | **Heart** | **Dome** |
| ![Cylinder](docs/images/shape-cylinder.png) | ![Heart](docs/images/shape-heart.png) | ![Dome](docs/images/shape-dome.png) |

### Light supports

| LED strip channel behind a curved panel | Tea-light base under a cylinder lamp |
|:---:|:---:|
| ![LED strip support](docs/images/support-led.png) | ![Lamp support](docs/images/support-lamp.png) |

The support is drawn in blue in the preview. See the [user guide](docs/USER_GUIDE.md#light-support) for
every option.

## Custom STL modes

Pick **Custom STL** under *Model settings*, choose an STL file (binary or ASCII;
drag & drop works too), and the *Custom STL* panel appears. Import is repaired
automatically (duplicate vertices welded, degenerate triangles dropped, normals
recomputed and orientation fixed) and reported under the picker: triangle count,
bounds in mm, watertight?, volume. A malformed or truncated file shows the reason
instead of crashing. Huge meshes are decimated for the preview and kept at full
resolution for export. Tick *Embed STL in project file* and the mesh travels
inside the `.lipo` project.

![Silhouette profile extracted from a vase-like STL: maximum radius per height slice (dots), with top/bottom margins held at full thickness](docs/images/custom-stl-profile.png)

*Silhouette mode: the radius-vs-height profile (blue) is extracted from the source
mesh; the amber bands are the top/bottom margins kept at full thickness.*

### Mode A — Silhouette (surfaces of revolution)

For lampshades, vases and cones. Choose the revolution axis (X/Y/Z through the
bounding-box centre), scale (keep original mm, or scale-to-fit *Maximum size*),
photo vertical placement (Fit / Fill / Center, plus a shift in mm) and the
top/bottom margins. The lithophane shell is rebuilt inside the extracted profile,
so the outer dimensions match the source; enable *cone/flare compensation* on
strongly tapered shapes. A degenerate profile (e.g. a flat plate) is rejected
with an explanation.

### Mode B — Face relief (brackets, plaques, light supports)

For non-revolution objects. Choose a face direction (+X … −Z, or tick *click a
face* and click one in the 3D preview), set the raise depth, embed/overlap (so
the relief shell unions cleanly with the body), inset from the silhouette edge,
and invert if bright should be recessed. Photo placement offers Fit (whole photo,
no crop), Fill (crop, focal-aware) and Stretch, plus scale %, X/Y offsets,
rotation and mirroring — reading direction is correct by default when the face is
viewed from outside. The output STL contains the original body plus the relief
shell; in 3MF they stay separate parts (*Custom body* / *Relief*).

**Soporte-style example.** Take a light-support bracket whose top is an
oval-cross-section extrusion, import it, choose face **+Z**, raise 5 mm, embed
0.2 mm, placement *Fit*. The photo is projected onto the curved top face only;
the slicer receives the bracket and the relief as separate 3MF parts, and the
overall height grows by exactly the raise depth. The test suite
(`FaceRelief_OvalExtrusion_ReliefOnlyOnChosenFace_BoundsPlusRaise`) covers this
fixture, including the not-mirrored check from both +Z and −Z.

### Mode C — Wrap displacement

Displaces the existing mesh along its vertex normals by photo luminance, with
cylindrical, spherical or planar UVs (STL files carry no UVs; *Existing UVs*
falls back to planar with a warning). Adaptive subdivision refines the mesh only
where the photo gradient is high, sharp features above the crease angle are
preserved, mirror-wrap keeps the cylindrical seam clean, and open meshes are
holed-filled/solidified. A coarse source mesh warns instead of silently losing
detail.

### Placement, preview and pipeline

The 2D placement view (bottom of the preview, face-relief mode) shows the photo
rectangle on the face; drag to move it, drag a corner to scale, drag the top
handle to rotate — the numeric fields stay in sync. Overall dimensions and the
estimated triangle count / STL size are shown before export, and generation runs
in the background with progress and cancel (export has a Cancel button too).

The *Image pipeline* panel adds manual crop, straighten rotation, auto
contrast/levels, contrast/brightness, sharpening, anti-banding dithering,
focal-point-aware fill cropping, and your choice of luminance weights
(perceptual / average / Rec.601) and transparent-pixel behaviour (blend to white,
flat, or full thickness). Settings apply to every image, so *Export all* is a batch.

### Printability checks

The *Printability* panel validates the preview mesh before export: watertight /
manifold, minimum wall vs nozzle size, overhangs, duplicate triangles, plus a
rough filament/time estimate. *Apply safe fixes* removes degenerate triangles,
fills holes and fixes winding. Printer presets (0.25–0.8 mm nozzles) set a
sensible nozzle size, resolution and thinnest layer together.

> **TODO (localisation):** new Custom STL / pipeline / printability strings are
> English in `en.json` and fall back to English in the other nine languages.

## Getting started

### Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (only needed to build; a self-contained build runs
  without it)
- Linux (X11 or Wayland via XWayland) or Windows 10/11

### Run from source

```bash
git clone <this-repository-url>
cd LithophaneGUI
dotnet run -c Release
```

### Tests

```bash
dotnet test LithophaneGUI.Tests/LithophaneGUI.Tests.csproj
```

Covers heightmap mapping, every shape watertight, STL/3MF round-trips,
project round-trip, the three custom-STL modes, STL robustness (ASCII,
inside-out, truncated), the image pipeline, printability and adaptive
resolution/simplification. CI builds and tests on Linux and Windows.

### Build a standalone executable

```bash
# Linux
dotnet publish -c Release -r linux-x64 --self-contained -o publish/linux

# Windows
dotnet publish -c Release -r win-x64 --self-contained -o publish/windows
```

Run `publish/linux/LithophaneGUI` or `publish\windows\LithophaneGUI.exe`.

### Install on Linux (application menu + `.lipo` file type)

```bash
dotnet publish -c Release -r linux-x64 --self-contained -o publish/linux
packaging/linux/install.sh publish/linux
```

This installs the app for the current user, without root. It adds:

- the app files in `~/.local/share/lithophane-maker`
- a `lithophane-maker` command in `~/.local/bin`
- a **Lithophane Maker** entry with its icon in the application menu
- the `.lipo` file type, so double-clicking a project opens it

To remove all of this, run `packaging/linux/install.sh --uninstall`.

### Languages and fonts

The app starts in your system language if it is one of the ten supported ones, otherwise in English;
the combo box at the top right of the preview switches languages at any time and remembers your
choice. Numbers keep the decimal separator of your system. Scripts other than Latin and Cyrillic
(Chinese, Devanagari, Bengali, Arabic) use the system's fonts, so on a minimal Linux install add
`fonts-noto` and `fonts-noto-cjk` (or your distribution's equivalent) if you see empty boxes instead
of letters. Translations live in `Assets/Lang/*.json`; corrections are welcome.

![Lithophane Maker in Portuguese, Chinese, Arabic (right-to-left) and Hindi](docs/images/languages.png)

![Help tooltips in Chinese, Hindi, Arabic and Urdu](docs/images/help-tooltip-languages.png)

### Command line

```bash
LithophaneGUI photo1.jpg photo2.png   # start with these images
LithophaneGUI my-lamp.lipo            # open a project
```

## Quick start

1. Click **Add images…** or drag photos onto the window.
2. Pick a **Shape** under *Model settings* and set the **Maximum size** (the longest side of the image,
   in mm).
3. Check the result in the 3D preview. Turn on **Backlit view** to judge the contrast.
4. Optional: choose a **Light source** under *Light support* to generate a base.
5. Click **Export…** and slice the file. Print it upright at 100% infill in white or natural PLA.
6. Press **Ctrl+S** to save the project as a `.lipo` file so you can come back to it later.

The [user guide](docs/USER_GUIDE.md) explains every setting and includes printing tips.

## Documentation

| Document | What's inside |
|---|---|
| [User guide](docs/USER_GUIDE.md) | Every setting, projects, export layouts, printing tips, troubleshooting |
| [How it works](docs/ARCHITECTURE.md) | Generation pipeline, mesh construction, light support modelling, preview renderer |

## Project structure

| Path | Purpose |
|---|---|
| `Core/GrayImage.cs` | Image loading → luminance |
| `Core/HeightMap.cs` | Luminance → thickness grid (border, repeat, mirror…) |
| `Core/Surfaces.cs` | Shape definitions (arc-length parameterised profiles, dome) |
| `Core/LithophaneGenerator.cs` | Builds the closed solid mesh (front, back, walls, stand) |
| `Core/LightSupportGenerator.cs` | Light support base, modelled as a signed distance field |
| `Core/SurfaceNets.cs` | Distance field → watertight mesh |
| `Core/StlReader.cs` / `MeshImporter.cs` | STL import: weld/repair/report, preview decimation, cached imports |
| `Core/CustomStlSurface.cs` / `CustomStlModes.cs` | Silhouette profile surface; face-relief and wrap-displacement generators |
| `Core/MeshAnalysis.cs` / `MeshValidator.cs` / `MeshSimplifier.cs` | Manifold analysis & hole filling; printability validation & presets; decimation |
| `Core/ImageProcessing.cs` | Crop/straighten/levels/sharpen/dither pipeline (Prompt 6) |
| `Core/StlWriter.cs` | Binary STL output |
| `Core/ThreeMfWriter.cs` | 3MF output with the picture, base and stand as separate parts |
| `Core/LithophaneProject.cs` | `.lipo` project file (JSON: settings + embedded images) |
| `Rendering/SoftwareRenderer.cs` | Multi-threaded z-buffer preview renderer |
| `Controls/PreviewControl.cs` | Interactive preview control |
| `Controls/ParameterHelp.cs` | Help tooltips: topics and the code-drawn sketches |
| `Localization/` | `Loc` (string tables, language detection, live switching) and the `{l:T Key}` XAML extension |
| `Assets/Lang/*.json` | One flat key → text table per language (`en.json` is the reference and fallback) |
| `MainWindow.axaml(.cs)` | UI |
| `Assets/` | Logo (`logo.svg`, plus `logo-small.svg` tuned for 16–32 px) and the app icon (`icon.ico`) |
| `packaging/linux/` | `.desktop` entry, `.lipo` MIME type, icons and `install.sh` for Linux |

The model stands upright (Z = up), which is the usual orientation for printing lithophanes.

## License

Released under the [MIT License](LICENSE).
