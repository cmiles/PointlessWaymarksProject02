# Pointed Horizons PMTiles Layer Generation

This folder contains scripts to generate offline vector basemaps, vector contour lines, raster hillshades, and 3D Terrain-RGB elevation layers for Pointed Horizons.

---

## 1. Vector Base Map Generation (`Extract-StateBaseMaps.ps1`)

Generates state-level offline PMTiles vector basemaps with outdoor recreation features (trails, dirt roads/tracks, trailheads, campsites, toilets, drinking water, peaks, shelters, picnic sites) enabled starting at minzoom 8 so `topo_style.json` has complete control over their styling and visibility at wider zoom levels. Sidewalks are included starting at minzoom 11.

Supports two operational modes:

### Mode 1: `Build` (Default & Recommended)
Downloads official Geofabrik OpenStreetMap (`.osm.pbf`) state extracts and builds custom vector PMTiles using a custom Protomaps Planetiler pipeline inside Docker (`protomaps-basemap-outdoor`).
- **Trails, paths, tracks, dirt roads, trailheads, campsites, toilets, drinking water, peaks**: minzoom 8 (allows `topo_style.json` to reveal them at wide zooms like zoom 10 on mobile).
- **Urban residential sidewalks**: minzoom 11 (avoids mobile tile bloat in dense cities).
- **Golf cart paths** (tagged with `golf=cartpath`, `golf:cartpath`, `golf:path`, `golf=path`, `service=golf_cart`): minzoom 12 and tagged as `kind_detail: cartpath` (so `topo_style.json` renders them subtly and keeps them out of genuine trail styling).
- Caches source `.osm.pbf` files and shared auxiliary sources (Natural Earth, water polygons, daylight landcover, Wikidata QRank) in `OsmDir` (`M:\PointlessWaymarksPublications\osm\sources`) for fast repeated builds.

```powershell
# Build basemap + contours/hillshade/terrain-rgb for Arizona:
.\Extract-StateBaseMaps.ps1 -States "Arizona"
.\Extract-StateBaseMaps.ps1 -States "AZ"

# Build multiple states as separate files:
.\Extract-StateBaseMaps.ps1 -States "AZ", "UT", "CO", "NM"

# Build basemap only (skip elevation/contours/hillshade):
.\Extract-StateBaseMaps.ps1 -States "AZ" -BaseMapOnly

# Build all 48 Contiguous US States (+ DC):
.\Extract-StateBaseMaps.ps1 -States "All"

# Force rebuild (re-download latest OSM extract and overwrite existing PMTiles):
.\Extract-StateBaseMaps.ps1 -States "AZ" -Overwrite

# Preview actions without downloading or building:
.\Extract-StateBaseMaps.ps1 -States "Washington" -DryRun

# List all state codes and bounding boxes:
.\Extract-StateBaseMaps.ps1 -List
```

### Mode 2: `Extract` (Fallback)
Extracts vector basemaps directly from upstream daily planet builds on `build.protomaps.com` using `go-pmtiles` and HTTP range requests.
*(Note: Upstream planet builds omit trails below zoom 13 and campgrounds/amenities below zoom 14).*

```powershell
# Extract upstream planet tiles for Arizona:
.\Extract-StateBaseMaps.ps1 -States "Arizona" -Mode Extract

# Extract a single combined PMTiles file for multiple states:
.\Extract-StateBaseMaps.ps1 -States "AZ", "UT" -Mode Extract -Combined
```

---

## 2. Topography & 3D Terrain Generation (`ContoursAndShading.ps1`)
Generates 3 offline layers from SRTM 1-arc-second `.hgt` DEM files in `M:\PointlessWaymarksPublications\dem`:
1. `[state]_contours.pmtiles`: 40-ft (12.192m) vector contour lines (zooms 10–13)
2. `[state]_hillshade.pmtiles`: Web Mercator raster hillshade (zooms 0–12)
3. `[state]_terrain_rgb.pmtiles`: Mapbox Terrain-RGB encoded elevation for 3D terrain perspective (zooms 5–12)

All intermediate files are processed in container memory/overlay storage (`/tmp`) and cleaned up immediately. The `dem` directory is mounted read-only (`:ro`).

```powershell
# Generate all 3 layers for a state:
.\ContoursAndShading.ps1 -States "Utah"
.\ContoursAndShading.ps1 -States "CO"

# Generate all 3 layers for multiple states:
.\ContoursAndShading.ps1 -States "AZ", "UT", "CO", "NM"

# Generate all 3 layers for all contiguous US states:
.\ContoursAndShading.ps1 -States "All"

# Generate only specific layers:
.\ContoursAndShading.ps1 -States "California" -Layers "Hillshade", "TerrainRgb"

# Preview what would be generated:
.\ContoursAndShading.ps1 -States "Nevada" -DryRun

# List all state codes and bounding boxes:
.\ContoursAndShading.ps1 -List
```

---

## 3. Universal MapLibre Style (`topo_style.json`)

`topo_style.json` (located in `PointedHorizons/PointedHorizons/topo_style.json` and bundled with all builds/packages) is a state-agnostic MapLibre style that works with **any state or custom basemap**:

- **Generic Source IDs**:
  - `base`: Vector basemap (OSM roads, landcover, water, places, POIs from `Extract-StateBaseMaps.ps1`)
  - `hillshade`: Raster hillshade tiles from `ContoursAndShading.ps1`
  - `contours`: Vector contour lines with 40ft interval & elevation labels from `ContoursAndShading.ps1`
  - `terrain`: Raster-DEM tiles with Mapbox RGB encoding for 3D terrain mesh

- **Dynamic Source Binding in Pointed Horizons**:
  When you enable any state's files (e.g. `utah_basemap.pmtiles`, `utah_contours.pmtiles`, `utah_hillshade.pmtiles`, `utah_terrain_rgb.pmtiles`), Pointed Horizons automatically matches them to these generic sources and auto-reconciles vector layer names.

- **How to Use**:
  1. Open Pointed Horizons.
  2. Open the hamburger menu and click **Configure PMTiles & Offline Storage**.
  3. Under **MapLibre Style JSON**, select `topo_style.json`.
  4. Enable the PMTiles files for whatever state(s) you are viewing.
  5. Click **Apply PMTiles** and choose the **PMTiles** base layer in the map controls.

---

## 4. DEM Peak & Highpoint Extraction (`Extract-DemPeaks.ps1`)

Extracts named mountain peaks, summits, volcanoes, and highpoints from OpenStreetMap (Overpass API) matching the exact 1°×1° bounding boxes of your SRTM DEM `.hgt` tiles, and writes `[TileKey].peaks.gpx` alongside each tile in standard GPX 1.1 format for easy editing in GIS and GPS tools.

- **Automatic DEM Elevation Sampling**: If an OSM node is missing an `ele` tag, elevation is read directly from the local `.hgt` binary raster.
- **Custom / Local Overpass Server**: Pass `-OverpassServer "http://localhost:12345"` to run against a local instance at full speed without throttle delays or public server rate limits.
- **Failover & Resilience**: Automatically tries multiple public Overpass API mirrors with backoff when no custom server is specified.
- **Filtering**: Supports filtering by individual tiles, state names, or minimum elevation.

```powershell
# Use a local Overpass instance (runs at full speed with 0s throttle delay):
.\Extract-DemPeaks.ps1 -OverpassServer "http://localhost:12345"
.\Extract-DemPeaks.ps1 -States "Arizona" -OverpassServer "http://localhost:8080"

# Extract peaks for a specific tile:
.\Extract-DemPeaks.ps1 -Tiles "N32W111"

# Extract peaks for multiple tiles:
.\Extract-DemPeaks.ps1 -Tiles "N32W111", "N32W110", "N31W111"

# Extract peaks for all DEM tiles covering a state:
.\Extract-DemPeaks.ps1 -States "Arizona"
.\Extract-DemPeaks.ps1 -States "AZ", "UT", "CO", "NM"

# Process all .hgt DEM tiles in the directory (skips already-extracted files):
.\Extract-DemPeaks.ps1

# Force re-extract and overwrite existing .peaks.gpx files:
.\Extract-DemPeaks.ps1 -States "AZ" -Overwrite

# List all discovered DEM tiles and check whether peaks GPX is present:
.\Extract-DemPeaks.ps1 -List

# Preview tile bounding boxes without sending API requests:
.\Extract-DemPeaks.ps1 -States "Utah" -DryRun
```


