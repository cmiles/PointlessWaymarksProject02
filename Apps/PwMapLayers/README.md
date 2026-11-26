# PwMapLayers

**PwMapLayers** is a poweruser Terminal User Interface (TUI) application for building and managing offline map layers in Cloud-Optimized **PMTiles** format for PointedHorizons and outdoor GIS mapping.

Published as a **self-contained, single-file Windows executable** (`PwMapLayers.exe`), it automatically launches in its own dedicated, styled terminal window when started.

---

## Key Capabilities

1. **Dedicated Terminal Window on Launch**:
   - Automatically opens in its own window using **Windows Terminal** (`wt.exe`), or a dedicated console window (`cmd /c start`), so you can double-click it, launch it from an IDE, run it from a desktop shortcut, or launch it from another app without terminal session conflicts.

2. **FSTopo Map Clearinghouse (Visual Map Selector & Mosaic Builder)**:
   - Contains a precomputed embedded database of all **10,677 official USDA Forest Service FSTopo 7.5-minute quads** across the United States.
   - **Interactive Map Popup:** Opens an interactive map in your browser displaying the exact boundaries and names of every FSTopo quad sheet.
   - **Visual Selection:** Drag or resize the selection box over any National Forest area; any quad whose boundary or center is even partially touched is highlighted in green with real-time counts and names.
   - **Fast Search:** Instant substring search across quad names (e.g., `Lemmon`, `Sedona`, `Sawtooth`, `Bridger`, `Yosemite`, `Whitney`).
   - **Streamlined Output:** Automatically downloads the official GeoTIFFs and converts them directly into a **Seamless Mosaic PMTiles** layer.

3. **Contours, Hillshade & 3D Terrain-RGB**:
   - Generates 40 ft (12.192m) vector contour lines (zooms 10-13) from SRTM 1-arc-second (`.hgt`) DEM tiles.
   - Generates Web Mercator multidirectional raster hillshades with pyramid overviews (zooms 0-12).
   - Encodes elevation into 24-bit Mapbox Terrain-RGB for 3D terrain mesh rendering (zooms 5-12).
   - **Boundary Selection:** Choose by US State(s), by coordinates, or via the **Interactive Map Popup** to draw any rectangular boundary across the contiguous USA.

4. **Outdoor Vector Basemaps (Planetiler)**:
   - Downloads OpenStreetMap extracts (`.osm.pbf`) from Geofabrik with live progress bars.
   - Compiles vector PMTiles basemaps using the custom `protomaps-basemap-outdoor` profile.
   - Preserves outdoor recreation features (hiking paths, cycleways, dirt tracks, trailheads, campgrounds, wilderness huts, water sources, mountain peaks) at wide zoom levels (zoom 8+ instead of upstream 13-15).

5. **DEM Peaks & Summits Extractor**:
   - Scans 1°x1° DEM `.hgt` tiles and queries OpenStreetMap's Overpass API for all named summits, peaks, and volcanoes.
   - Automatically reads summit elevations directly from the binary `.hgt` grid if the OSM node lacks an `ele` tag.
   - Outputs standard GPX 1.1 files (`[TileKey].peaks.gpx`).

6. **GeoPDF & GeoTIFF to Raster PMTiles Converter**:
   - Directly converts USGS 7.5-minute topographic GeoPDFs or general GeoTIFFs into Web Mercator raster PMTiles with automatic pyramid overviews.
   - Supports both single-sheet conversion and multi-sheet seamless mosaicing.

7. **Pre-flight Diagnostics & Directory Settings**:
   - Checks Docker Desktop daemon status and required container images at startup.
   - Verifies disk space and write permissions on target drives.
   - Allows viewing and modifying Output, DEM, OSM, and Temp directories with persistent storage in `%LOCALAPPDATA%\PointlessWaymarks\PwMapLayers\settings.json`.

---

## Running PwMapLayers

### Option A: Run the Standalone Single-File Executable
The single-file self-contained executable has been published to:
```powershell
.\bin\Release\net10.0\win-x64\publish\PwMapLayers.exe
```

*(Note: Pass `--direct` if you ever want to run directly inside your existing terminal without spawning a new window).*

### Option B: Run via .NET CLI
```powershell
cd e:\Code\pwp-04\Apps\PwMapLayers
dotnet run
```

---

## Default Working Directories

| Setting | Default Path | Purpose |
| :--- | :--- | :--- |
| **Output Directory** | `M:\PointlessWaymarksPublications\pmtiles` | Destination for `.pmtiles` map layers |
| **DEM Directory** | `M:\PointlessWaymarksPublications\dem` | Source for 1°x1° SRTM `.hgt` elevation files |
| **OSM Directory** | `M:\PointlessWaymarksPublications\osm` | Cache for Geofabrik `.osm.pbf` extracts |
| **Temp Directory** | `%TEMP%\PwMapLayers` | Temporary working storage and staging |

*(If drive `M:\` is not present, PwMapLayers automatically defaults to `%USERPROFILE%\PointlessWaymarks` and allows interactive customization).*
