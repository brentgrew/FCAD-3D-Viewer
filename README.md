# FCAD 3D Viewer

A lightweight, GPU-accelerated Windows 3D model viewer built with C# / .NET 10 and OpenGL 3.3 Core — complete with Windows Explorer 3D thumbnail icons and an interactive 3D Preview Pane.

## Features
- **Supported 3D Formats:**
  - **FCAD** (`.fcad`) — FantasyCAD 3D projects
  - **STL** (`.stl`) — Binary (multi-threaded, VisCAM/Magics color support) & ASCII
  - **Wavefront OBJ** (`.obj`) — Triangles, quads, n-gons, normals, vertex colors
  - **3MF** (`.3mf`) — 3D Manufacturing Format, including transforms, components, and colors
  - **PLY** (`.ply`) — ASCII, Binary Little-Endian, and Binary Big-Endian (with vertex colors)
  - **glTF 2.0** (`.glb`, `.gltf`) — Binary GLB and JSON glTF with node hierarchy, materials, and vertex colors
- **Windows Explorer 3D Thumbnail Icons:**
  - High-speed CPU software rasterizer with 2x SSAA and 3-point studio lighting renders crisp 3D file icons directly in Explorer.
  - Customizable icon color (presets + custom color picker) configurable during setup or anytime later inside the app.
- **Interactive Explorer Preview Pane (`Alt+P`):**
  - Orbit, zoom, and pan 3D models directly inside Windows Explorer's Preview Pane without even opening the app.
- **Performance Highlights:**
  - **Zero idle CPU/GPU usage:** renders on demand only when the camera or settings change.
  - **Instant parsing:** zero-allocation `Span<byte>` / `MemoryMarshal` parsers load 200,000-triangle binary STLs in ~16 ms.
  - **ReadyToRun single-file `.exe`:** fast cold startup with no Electron/Chromium bloat.

## Installation

### Windows Installer (Recommended)
Run **`FCAD3DViewer-Setup-1.0.0.exe`** (packaged in `FCAD3DViewer-Setup-1.0.0.zip`). The installer:
1. Checks for the **Microsoft .NET 10.0 Windows Desktop Runtime (x64)** and automatically downloads and installs it if missing.
2. Lets you choose whether to make **FCAD 3D Viewer** the default viewer for supported 3D formats.
3. Lets you enable **Windows Explorer 3D preview icons** and the **interactive 3D Preview Pane**.
4. Includes a **color picker** for 3D preview icons (which you can also change anytime later in-app).

### Build from Source
Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/) (and [Inno Setup 6](https://jrsoftware.org/isinfo.php) to compile the installer).

```powershell
# Build portable release binaries into .\publish
.\Publish.ps1

# Or install directly for the current user and register file associations
.\Publish.ps1 -Install -RegisterDefaults
```

To compile the Windows installer:
```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" "Installer\FCAD3DViewer.iss"
```

### CLI Registration Flags
- `FCAD3DViewer.exe --register` — registers default viewer file associations + 3D Explorer icons & interactive Preview Pane
- `FCAD3DViewer.exe --register-defaults` — registers default viewer file associations only
- `FCAD3DViewer.exe --register-thumbnails` — registers 3D Explorer icons & interactive Preview Pane only
- `FCAD3DViewer.exe --unregister` — removes all FCAD 3D Viewer registry entries

## Controls & Shortcuts

### Main Viewer
| Input | Action |
|---|---|
| **Left-Drag** | Orbit camera |
| **Right / Middle-Drag** (or **Shift + Left-Drag**) | Pan camera |
| **Scroll Wheel** | Zoom |
| **Double-Click** / **`R`** / **`Home`** | Reset camera |
| **`Ctrl + O`** | Open file (or drag & drop onto window) |
| **`Left` / `Right`** (or `PgUp` / `PgDn`) | Previous / Next 3D model in folder |
| **`1` – `7`** | Front, Back, Right, Left, Top, Bottom, Isometric |
| **`W`** | Cycle Solid / Wireframe Overlay / Wireframe Only |
| **`F`** | Toggle Flat / Smooth shading |
| **`G`** | Toggle Ground Grid |
| **`B`** | Toggle Bounding Box |
| **`O`** | Toggle Orthographic / Perspective |
| **`Z`** | Toggle Z-Up / Y-Up orientation |

### Windows Explorer Preview Pane (`Alt+P`)
| Input | Action |
|---|---|
| **Left-Drag** | Orbit 3D model |
| **Scroll Wheel** | Zoom in / out |
| **Right-Drag** | Pan |
| **Double-Click** | Reset view |
