# PaintShifter – User Guide

This guide explains every part of PaintShifter in plain words: what each button does, how to do common jobs, and what the program **can** and **cannot** do.

> 💡 Hover over almost any button in the program to see a short tip and its keyboard shortcut.
> Press **Guide** (top left, under File) or **Shift+F1** to open this guide from the program.

---

## Contents

1. [The window at a glance](#1-the-window-at-a-glance)
2. [The top bar (ribbon)](#2-the-top-bar-ribbon)
3. [The left panel](#3-the-left-panel)
4. [The Layers panel](#4-the-layers-panel)
5. [The History panel](#5-the-history-panel)
6. [The status bar](#6-the-status-bar)
7. [Mouse, pen and touch screen](#7-mouse-pen-and-touch-screen)
8. [How to… (common jobs)](#8-how-to-common-jobs)
9. [Files: opening, saving, exporting, converting](#9-files-opening-saving-exporting-converting)
10. [Keyboard shortcuts](#10-keyboard-shortcuts)
11. [The command line](#11-the-command-line)
12. [What PaintShifter can and cannot do](#12-what-paintshifter-can-and-cannot-do)
13. [Problems and solutions](#13-problems-and-solutions)

---

## 1. The window at a glance

```text
┌───────────────────────────────────────────────────────────────────────┐
│  File  │  Tools  │  Shapes  │  Image  │  Brush  │  Color   ← top bar  │
├─────────────┬───────────────────────────────────────────┬─────────────┤
│ New Document│                                           │   Layers    │
│ Save folder │        The image (drawing area)           │             │
│ Undo memory │   grey area around it = outside the image │   History   │
│ Layout      │                                           │             │
│ Pen & touch │                                           │             │
├─────────────┴───────────────────────────────────────────┴─────────────┤
│ Status bar: file · mouse position · image size · zoom · layer         │
└───────────────────────────────────────────────────────────────────────┘
```

- **Checkerboard** (grey and white squares) = transparent pixels. Nothing is there.
- **Grey area** around the image = outside the picture. You cannot draw there.

---

## 2. The top bar (ribbon)

### File

| Button | What it does |
|---|---|
| **Open** | Opens an image, a PSD with layers, or a PDF (Ctrl+O) |
| **Save** | Saves to the same file (Ctrl+S). The first time, it asks for a name |
| **Save As** | Saves under a new name or in another format (Ctrl+Shift+S) |
| **Export…** | Saves a **copy** in another size or format. The image on screen is not changed unless you choose that (Ctrl+E) |
| **Batch…** | Converts many images at once, for example a whole folder of PSD to PNG |
| **Keys…** | Shows all keyboard shortcuts, and lets you change them (F1) |
| **Guide** | Opens this user guide in your web browser (Shift+F1) |

### Tools

Pick **one** tool at a time. The letter in brackets is its key.

| Tool | How to use it |
|---|---|
| **Pencil (B)** | Click or drag to draw. **Right mouse button erases** |
| **Eraser (E)** | Drag to make pixels transparent |
| **Fill (G)** | Click an area to fill it with the colour (like a paint bucket) |
| **Picker (I)** | Click a pixel to take its colour |
| **Text (A)** | Click where the text should go, then type (see [How to add text](#add-text)) |
| **Zoom (Z)** | Click = zoom in, right-click = zoom out, drag a box = zoom into that box |
| **Select (S)** | Drag a box to select. Drag inside the box to move what is selected |
| **Undo / Redo** | Go one step back or forward (Ctrl+Z / Ctrl+Y) |

### Shapes

| Shape | How to draw it | Hold Shift for… |
|---|---|---|
| **Line (L)** | Drag from start to end | 45° steps |
| **Rectangle (R)** | Drag from corner to corner | a square |
| **Ellipse (O)** | Drag a box around it | a circle |
| **Triangle (T)** | Drag a box around it | equal sides |

The list under the shapes chooses **Outline** (only the edge, as thick as the brush size) or **Fill** (solid shape).

### Image

These change the **whole image** (all layers).

| Button | What it does |
|---|---|
| **⟲ Rotate / Rotate ⟳** | Turn 90° left / right |
| **Flip ↔ / Flip ↕** | Mirror left–right / top–bottom |
| **Size…** | Change the size, or convert to a screen, icon or sprite size (Ctrl+W). If something is selected, only that part is used |
| **Crop** | Cut the image down to the selection (Ctrl+Shift+X) |

### Brush

| Control | What it does |
|---|---|
| **Brush size** | How thick the pencil, eraser and shape outlines are (in pixels) |
| **Zoom slider** | 1× to 64×. 8× means every image pixel is an 8 × 8 square on screen |
| **Fit** | Shows the whole image in the window (Ctrl+0) |
| **100%** | Real size: one image pixel = one screen pixel (Ctrl+1) |
| **Layers (F7)** | Show or hide the Layers panel |
| **History (F8)** | Show or hide the History panel |
| **Pixel grid** | Thin lines between pixels (only from 4× zoom) |

### Color

- **Big box** = the colour you draw with. Click it to change it.
- **Hex box** (`#000000`) = type a colour code, for example `#FF0000` for red.
- **Palette**:
  - The **first box (checkerboard)** is *transparent*: drawing or filling with it erases.
  - The next 27 boxes are ready-made colours. To change one, select it and use **Change color**. Right-click it to put the default colour back.
  - The **bottom row** (7 boxes) is for **your own colours**. Click an empty **+** box to choose a colour for it. Right-click a box for *Put current colour here*, *Clear this box* or *Clear all my colours*.
- **Change color ▾** opens a colour spectrum for the selected box.

Your own colours are remembered when you close the program.

---

## 3. The left panel

| Section | What it does |
|---|---|
| **New Document** | Choose a **preset** (sprites 16–256, screens HD/Full HD/4K, paper A5–A3, Letter, or Custom), the **size** and the **DPI**, then press **Create** (Ctrl+N) |
| **Save folder** | Where images are saved by default. **Change…** picks another folder, and **Show folder** opens it in File Explorer |
| **Undo memory** | How much memory undo may use. It is chosen from your PC's RAM (8 GB PC → 512 MB, 16 GB → 1 GB, …). The text below shows how much is used now |
| **Screen layout** | **Auto** picks by window size. **Compact** makes the right side smaller, which is good on a laptop. **Full** gives room for everything |
| **Pen and touch** | See [Mouse, pen and touch screen](#7-mouse-pen-and-touch-screen) |

---

## 4. The Layers panel

Layers are like clear plastic sheets stacked on top of each other. You draw on **one layer at a time**, the selected one (blue).

| Control | What it does |
|---|---|
| **Number** | Layers are numbered from the top: **1 = top layer** |
| **☑ tick box** | Show or hide the layer. You cannot draw on a hidden layer |
| **Click** | Select the layer to draw on |
| **Double-click** | Rename the layer |
| **Right-click** | More options, for example **Flatten image** |
| **+ New** | New empty layer above the selected one (Ctrl+Shift+N) |
| **Duplicate** | Copy of the selected layer (Ctrl+J) |
| **Delete** | Removes the selected layer |
| **▲ Up / ▼ Down** | Moves the layer in front of or behind the others |
| **Merge ↓** | Joins the layer with the one below it |
| **Blend** | How the layer mixes with the layers below (see below) |
| **Opacity** | 100% = solid, 50% = half see-through, 0% = invisible |

**Blend modes in simple words**

| Mode | What it looks like | Good for |
|---|---|---|
| Normal | Covers what is below | Most drawing |
| Multiply | Makes darker | Shadows |
| Screen | Makes lighter | Light and glow |
| Overlay | More contrast | Colouring, mood |
| Darken | Keeps the darker colour | Effects |
| Lighten | Keeps the lighter colour | Effects |
| Add | Strong light | Fire, magic, glow |
| Difference | Inverts where it is bright | Special effects |

---

## 5. The History panel

The History panel is a list of everything you have done, newest at the bottom.

- **Click a step** to go back to exactly how the image looked then.
- **Grey steps** are steps you went back past. You can still click them to go forward again.
- If you do something new after going back, the grey steps disappear.
- **"Start (older steps removed)"** means the oldest steps were dropped to save memory.

> History is **not** saved in the file. When you close the program, undo starts fresh next time.

---

## 6. The status bar

The bar at the bottom shows:
- the **file name**, or *New image – not saved yet*
- the **mouse position** in image pixels (x, y)
- the **image size** and the **zoom**
- which **layer** you are on, for example *Layer 2 of 3: Shadow*
- short messages, for example *Image is now 64 × 64 px*
- with a pen: the **pressure**, for example *Pen 64% → 6 px*

A `*` after the name in the window title means there are **unsaved changes**.

---

## 7. Mouse, pen and touch screen

### Mouse

| Action | Result |
|---|---|
| Left button | Use the tool |
| Right button | Erase (Pencil), zoom out (Zoom tool) |
| Middle button (press the wheel) + drag | Move around in the image |
| Wheel | Scroll up and down |
| Ctrl + wheel | Zoom in and out |

### Touch screen (fingers)

Choose how fingers work under **Pen and touch** in the left panel:

| Setting | One finger | Two fingers |
|---|---|---|
| **Finger: draws (zoom outside the image)** | Draws on the image. On the grey area it moves the view | **Pinch on the grey area** to zoom. Two fingers on the image do not zoom |
| **Finger: move and pinch-zoom** | Moves the view, never draws | Pinch anywhere to zoom |

Tips:
- Use **"draws"** when you have no pen.
- Use **"move and pinch-zoom"** when you draw with a pen. Then the pen draws and your fingers only move and zoom.
- If the image fills the whole window, there is no grey area to pinch on. Press **Fit** (Ctrl+0) first.

### Pen

> ⚠️ **The pen has not been tested with a real pen yet.** It is built in, but may need changes.

- **Pressure**: press lightly for a thin line, harder for up to the full **Brush size**. Turn this off with the tick box *Pen pressure changes brush size*. It works best with Brush size 4 or more.
- **Buttons on the pen** (Lenovo Digital Pen): both side buttons **erase** while you hold them.
- **Palm rejection**: while the pen is near the screen, touches are ignored, so your hand can rest on the screen.
- The pen needs a battery (the Lenovo Digital Pen uses one **AAAA** battery). Without it, nothing happens.

---

## 8. How to… (common jobs)

### Make a new sprite
1. Under **New Document**, choose **Sprite 32 × 32** (or another size).
2. Press **Create**.
3. Pick **Pencil (B)** and a colour, and draw. The background is transparent.
4. Press **Save** and choose **PNG** (keeps transparency).

### Erase
- Use the **Eraser (E)**, **or**
- hold the **right mouse button** with the Pencil, **or**
- choose the **transparent box** (checkerboard) in the palette and draw or fill.

### Fill an area
1. Pick **Fill (G)** and a colour.
2. Click inside the area. Everything with the same colour that touches it is filled.

### Copy, move and paste
1. Pick **Select (S)** and drag a box.
2. **Ctrl+C** copies, **Ctrl+X** cuts, and **Delete** makes it transparent.
3. **Ctrl+V** pastes. Drag the pasted piece to where you want it.
4. Press **Enter** or click outside to place it.

You can also paste a **screenshot** from Windows (Win+Shift+S, then Ctrl+V).

### <a id="add-text"></a>Add text
1. Pick **Text (A)** and click where the text should start.
2. Choose the **font**, **size**, **bold** or **italic** in the text box that opens.
3. Type. **Enter** gives a new line, and **Ctrl+Enter** finishes.
4. Click outside the box to finish, or press **Esc** to cancel.

**Smooth edges** off = sharp pixels, which is best for sprites. Use **Get fonts…** to find free pixel fonts, and **Add font file…** to install a downloaded `.ttf` or `.otf`.

> Text becomes pixels when you finish. You cannot edit the words afterwards, so undo and type again.

### Make an image bigger or smaller
1. Press **Size…** (Ctrl+W).
2. Choose a preset (screen, phone, icon, Steam, sprite tile), **Percent**, or **Custom size**.
3. If the shape is different, choose how it fits:
   - **Fit** = the whole image, with transparent edges
   - **Fill** = fills everything, cuts the edges
   - **Stretch** = exact size, may look squeezed
4. **Whole steps only** keeps pixels sharp (×2, ×3 …), which is best for sprites. **Smooth** is best for photos.
5. Choose **Apply** to change the image, or **Export…** to save a copy.

### Work with layers
1. Show the Layers panel (**F7**).
2. Press **+ New** and draw shadows on the new layer.
3. Set **Blend** to **Multiply** and lower the **Opacity**.
4. Save as **PSD** to keep the layers. Saving as PNG flattens everything into one picture.

### Open a PDF
1. **Open** a `.pdf` file.
2. Choose the **page** and the **resolution** (higher = sharper and bigger).
3. **Transparent background** removes the white paper.
4. **All pages as layers** puts every page on its own layer.

### Convert many images (Batch)
1. Press **Batch…**.
2. **Choose folder…** or **Choose files…**. Tick **Include sub-folders** if needed.
3. Choose the **format**, and the size if you want (keep size, percent, max size, exact size, pixel scale ×2…).
4. Press **Convert**. The results go to a **converted** folder next to the originals, unless you choose another folder.

---

## 9. Files: opening, saving, exporting, converting

| Format | Open | Save | Keeps transparency | Keeps layers |
|---|:-:|:-:|:-:|:-:|
| PNG | ✅ | ✅ | ✅ | ❌ |
| PSD (Photoshop) | ✅ | ✅ | ✅ | ✅ |
| PSB (big Photoshop) | ✅ | ❌ | ✅ | ✅ |
| JPG | ✅ | ✅ | ❌ (white background) | ❌ |
| WebP | ✅ | ✅ | ✅ | ❌ |
| BMP, TGA, TIFF | ✅ | ✅ | ✅ | ❌ |
| GIF | ✅ | ✅ | ✅ (on/off only) | ❌ |
| ICO, DDS | ✅ | ❌ | ✅ | ❌ |
| PDF | ✅ (pages as pictures) | ✅ | ✅ | ❌ |

- **Save** changes the file you are working on. **Export** makes a new file and leaves your work as it is.
- After exporting in a new size, PaintShifter asks: **Change image too**, **Just save**, or **Show in folder**.
- If you close with unsaved changes, PaintShifter asks whether you want to save.
- You can **drag and drop** image files onto the window to open them.

---

## 10. Keyboard shortcuts

Press **F1** to see the full list, search in it, and change any shortcut.

| Key | Action | Key | Action |
|---|---|---|---|
| Ctrl+N | New image | B | Pencil |
| Ctrl+O | Open | E | Eraser |
| Ctrl+S | Save | G | Fill |
| Ctrl+Shift+S | Save As | I | Colour picker |
| Ctrl+E | Export | A | Text |
| Ctrl+Z | Undo | S | Select |
| Ctrl+Y or Ctrl+Shift+Z | Redo | Z | Zoom tool |
| Ctrl+C / X / V | Copy / Cut / Paste | L | Line |
| Ctrl+A | Select all | R | Rectangle |
| Delete | Delete selection | O | Ellipse |
| Enter | Place pasted piece | T | Triangle |
| Esc | Cancel / remove selection | Ctrl+W | Image size |
| Ctrl+Shift+X | Crop to selection | Ctrl+0 | Zoom to fit |
| Ctrl+Shift+N | New layer | Ctrl+1 | Zoom 100% |
| Ctrl+J | Duplicate layer | Ctrl+G | Pixel grid |
| F7 | Layers panel | F8 | History panel |
| F1 | All shortcuts | Shift+F1 | This user guide |

**Changing a shortcut:** press **F1**, find the command, press **Change…**, and press the new keys.
- If the keys are already used, you get a warning and can choose to move them.
- **Add as extra** gives a command two shortcuts.
- **↺** puts one shortcut back, and **↺ Reset all** puts all of them back.

> On a laptop, the F-keys may need **Fn** held down. Fn+Esc turns Fn Lock on or off on most Lenovo keyboards.

---

## 11. The command line

You can convert images without opening the window, for example in PowerShell:

```powershell
PaintShifterCli convert D:\Sprites\*.psd --to png --scale 4
PaintShifterCli convert hero.psd --to png --size 1920x1080 --fit fit
PaintShifterCli convert report.pdf --to png --dpi 300
PaintShifterCli convert D:\Comic --to pdf --combine --out D:\Done
```

While developing, use `dotnet run -- convert …` instead of `PaintShifterCli convert …`.
Run `PaintShifterCli --help` to see every option. The [README](../README.md#command-line) has a table of them.

---

## 12. What PaintShifter can and cannot do

### ✅ It can
- Draw pixel art with pencil, eraser, fill, shapes and text
- Work with transparent backgrounds
- Use layers with blend modes and opacity, and save them in PSD
- Open Photoshop files with layers, and PDF pages
- Undo thousands of steps and jump back in History
- Change size, rotate, flip and crop
- Convert many images at once, from the window or the command line
- Use a touch screen: draw with a finger and pinch to zoom
- Let you change every keyboard shortcut

### ❌ It cannot (yet)
- **Soft brushes** or airbrush. The pencil always gives hard, sharp pixels
- **Lasso or magic wand** selection. Only rectangle selection
- **Filters** such as blur, sharpen, brightness/contrast or hue
- **Layer masks**, adjustment layers or layer effects (shadow, glow)
- **Edit text after it is placed.** Text becomes pixels
- **Several images at once** in tabs. Only one image is open at a time
- **Animation.** GIF files are opened and saved as one picture
- **Edit PDF text.** PDF pages are opened as pictures
- **Keep Photoshop extras.** Text layers, effects and smart objects from Photoshop become normal pixel layers. Blend modes PaintShifter does not have become Normal
- **Save undo history** in the file
- **Zoom out below 1×** (100%)
- **Pen**: built in but **not tested with a real pen yet**

---

## 13. Problems and solutions

| Problem | Solution |
|---|---|
| I can't draw | Is the layer hidden (no tick in the Layers panel)? Is the colour the transparent box? Is a tool such as Zoom or Select chosen? |
| Drawing does nothing on the image | You may be drawing on a hidden or fully transparent (Opacity 0%) layer |
| The finger only moves the image | Set **Finger: draws** under Pen and touch |
| Pinching does not zoom | In "draws" mode, pinch on the **grey area**, not on the image. Press **Fit** if there is no grey area |
| The pen does nothing | Check the battery (AAAA). Hold the tip just above the screen: you should see a small dot |
| F1, F7, F8 don't work | Hold **Fn**, or press Fn+Esc to turn on Fn Lock |
| The colours look wrong after saving as JPG | JPG has no transparency and changes colours slightly. Use PNG for sprites |
| Layers are gone after saving | PNG, JPG and other formats flatten the image. Save as **PSD** to keep layers |
| Undo stopped early | The undo memory is full. Choose a bigger preset under **Undo memory** |
| The program looks cramped on a laptop | Set **Screen layout** to **Compact** |
