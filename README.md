# PaintShifter

A simple Photoshop-style drawing program and image converter for Windows, made for **pixel art and game sprites** (transparent background, sharp pixels).
It opens and saves Photoshop **PSD files with layers**, reads **PDF pages**, and converts many images at once – from the program or from the command line.

Built with **C# / .NET 10** and **Avalonia 12**. Image files use **Magick.NET**, and PDF pages are read with **PDFium**.

📖 **New to PaintShifter?** Read the [User Guide](docs/UserGuide.md). It explains every button, how to do common jobs, and what the program can and cannot do.

---

## Features

**Drawing**
- Pencil, eraser, fill, colour picker, text with pixel fonts
- Line, rectangle, ellipse and triangle (outline or filled; hold Shift for straight angles, squares and circles)
- Select tool: copy, cut, paste (also screenshots from Windows), move, delete, crop to selection
- Checkerboard background shows transparency
- Zoom up to 64×, pixel grid from 4×, zoom tool with drag-a-box

**Layers** (like Photoshop)
- New, duplicate, delete, move up/down, merge down, flatten
- Show/hide, opacity, and blend modes: Normal, Multiply, Screen, Overlay, Darken, Lighten, Add, Difference
- Layers are numbered from the top (top layer = 1)
- Saved in PSD with blend modes and hidden layers kept

**Undo and history**
- Undo/redo for every action, limited by memory (preset chosen from your PC's RAM)
- Only the changed area of a stroke is stored, so thousands of steps fit
- History panel (F8): click any step to jump back to it

**Files and converting**
- Open: PNG, PSD/PSB, JPG, WebP, BMP, GIF, TGA, TIFF, ICO, DDS, PDF
- Save: PNG, PSD, JPG, WebP, BMP, GIF, TGA, TIFF, PDF
- Export a copy in another size or format; size presets for screens, icons and sprites (×2, ×3, ×4)
- Batch convert whole folders (File → Batch…)
- Drag and drop files onto the window

**Keyboard shortcuts**
- About 50 commands, all listed in the Keys window (**F1**)
- The **Guide** button (Shift+F1) opens the user guide in your browser, also without internet
- Every shortcut can be changed, and the program warns about conflicts; changes are remembered
- Screen layout Auto / Compact / Full for small laptop screens

**Pen and touch screen**
- Finger drawing: a finger on the image draws, and you pinch with two fingers on the grey area around the image to zoom
- "Move and pinch-zoom" mode: fingers only move and zoom, never draw
- Pen pressure changes brush size, the pen's eraser button erases, and a hand resting on the screen is ignored while the pen is in use

> ⚠️ **The pen support has not been tested with a real pen yet** (only finger touch has been tested on a Lenovo Yoga 7).
> Pen pressure and the eraser button are built in and covered by automatic tests, but they may need adjusting once tried with a real pen.

---

## Getting started

Requirements: Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/ronhr0626/PaintShifter.git
cd PaintShifter
dotnet run
```

Open an image directly at start:

```powershell
dotnet run -- D:\Sprites\hero.psd
```

### Make a ready-to-use program

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o ..\PaintShifter-app
```

This creates `PaintShifter.exe` and `PaintShifterCli.cmd` in the `PaintShifter-app` folder.

---

## Command line

Convert images without opening the window. In a terminal, use `PaintShifterCli` (it waits and shows the output), or `dotnet run --` while developing.

```text
PaintShifterCli convert <files or folders> --to <format> [options]
```

| Option | What it does |
|---|---|
| `--to png` | Format to make (required) |
| `--out <folder>` | Where to save (default: a `converted` folder next to the originals) |
| `--size 1920x1080` | Exact size, together with `--fit fit\|fill\|stretch` |
| `--max 512x512` | Make big images smaller, never bigger |
| `--percent 50` | Scale in percent |
| `--scale 4` | Pixel scale ×2…×16 with sharp pixels (sprites) |
| `--smooth` | Soft scaling (photos) instead of sharp pixels |
| `--dpi 300` | Resolution for PDF pages (default 150) |
| `--combine` | With `--to pdf`: all images as pages in one PDF |
| `-r` | Also look in sub-folders |
| `--overwrite` | Replace files that already exist |

Examples:

```powershell
PaintShifterCli convert D:\Sprites\*.psd --to png --scale 4
PaintShifterCli convert hero.psd --to png --size 1920x1080 --fit fit
PaintShifterCli convert report.pdf --to png --dpi 300
PaintShifterCli convert D:\Comic --to pdf --combine --out D:\Done
```

Run `PaintShifterCli --help` for the full list.

---

## Main keyboard shortcuts

| Key | Action | Key | Action |
|---|---|---|---|
| Ctrl+N / O / S | New / Open / Save | B | Pencil |
| Ctrl+Shift+S | Save As | E | Eraser |
| Ctrl+E | Export | G | Fill |
| Ctrl+Z / Ctrl+Y | Undo / Redo | I | Colour picker |
| Ctrl+C / X / V | Copy / Cut / Paste | A | Text |
| Ctrl+A | Select all | S | Select |
| Ctrl+W | Image size | L / R / O / T | Line / Rectangle / Ellipse / Triangle |
| Ctrl+Shift+X | Crop to selection | Z | Zoom tool |
| Ctrl+Shift+N | New layer | Ctrl+0 / Ctrl+1 | Zoom to fit / 100% |
| Ctrl+J | Duplicate layer | Ctrl+G | Pixel grid |
| F7 / F8 | Layers / History panel | F1 / Shift+F1 | All shortcuts / User guide |

Right mouse button erases with the pencil. Middle mouse button or the scroll bars move the view.

---

## Tests

The `PaintShifter.Tests` folder has 35 automatic tests (xUnit + Avalonia Headless). They run the real program window without showing it.

```powershell
dotnet test PaintShifter.Tests
```

What they check:
- **Undo**: exact pixels back after undo/redo, small strokes use little memory, the memory limit drops the oldest steps, History jumps
- **Blend modes**: the colour maths for every mode and for opacity
- **Files**: PNG round trip, PSD keeps layers, blend modes and hidden layers, size fit/stretch
- **Command line**: `convert` with `--scale`, `--size`, `--out`, and error codes
- **Shortcuts**: save/load, conflicts, reset to default
- **Pen and touch**: pressure → brush size, tapered lines, finger drawing without zooming, pinch zoom on the grey area

The tests use their own settings folder, so they never change your PaintShifter settings.

---

## Project structure

```text
PaintShifter/
├── Program.cs, App.axaml       start-up (program window or command line)
├── MainWindow.axaml(.cs)       the main window, ribbon, panels and all commands
├── Cli.cs                      command line: convert / --help
├── Commands/                   command list and keyboard shortcuts
├── Controls/                   Layers panel, History panel
├── Dialogs/                    Size/Export, Batch, Shortcuts, key capture, PDF import, questions
├── Drawing/                    pixels, layers, blend modes, the drawing surface
├── Files/                      open/save (Magick.NET), PSD layer data, PDF, settings, batch
├── History/                    undo/redo with memory limit
├── Tools/                      tool types and drawing maths (lines, shapes, fill)
├── Assets/                     pixel fonts (SIL Open Font License)
└── PaintShifter.Tests/         automatic tests
```

---

## Status

| Part | Status |
|---|---|
| Drawing, shapes, text, select | ✅ Done |
| Layers and blend modes, PSD | ✅ Done |
| Undo with memory limit, History panel | ✅ Done |
| Changeable keyboard shortcuts | ✅ Done |
| Command line and batch convert | ✅ Done |
| Touch screen (finger) | ✅ Done |
| Pen (pressure, eraser button) | ⚠️ Built in, **not yet tested with a real pen** |
| Automatic tests | ✅ 35 tests |

Settings are saved in `%APPDATA%\PaintShifter\settings.json`, and images go to `Pictures\PaintShifter` by default.
