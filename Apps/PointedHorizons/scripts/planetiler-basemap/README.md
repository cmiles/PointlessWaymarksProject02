# protomaps-basemap-outdoor

Custom Protomaps Planetiler profile for Pointed Horizons that compiles OpenStreetMap `.osm.pbf` state extracts into PMTiles vector basemaps with outdoor recreation features available at wider zoom levels.

## Key Differences from Upstream Protomaps Basemaps

1. **Outdoor Hiking / Running / Biking Roads (`Roads.java`)**:
   - `highway=path`, `cycleway`, `bridleway`, `footway`, `steps`: `pm:minzoom = 8` (upstream: 13).
   - `highway=track` (dirt/gravel roads): `pm:minzoom = 8` (upstream: 12).
   - `highway=steps`: `pm:minzoom = 8` (upstream: 14).
   - `footway=sidewalk`, `crossing`, `corridor`: `pm:minzoom = 11` (upstream: 14). Preserved at zoom 11+ to prevent urban tile bloat and lag on mobile devices while still providing high-detail urban pedestrian networks.

2. **Outdoor POIs & Amenities (`Pois.java`)**:
   - `trailhead`, `guidepost`, `camp_site`, `campsite`, `toilets`, `drinking_water`, `water_point`, `watering_place`, `spring`, `peak`, `viewpoint`, `wilderness_hut`, `alpine_hut`, `shelter`, `picnic_site`: `pm:minzoom = 8` (upstream: 13–15).
   - Removed outdoor amenities from the unnamed feature demotion filter so backcountry trailheads, water sources, and wilderness toilets without a `name` tag are preserved at zoom 8 rather than demoted to zoom 16.

3. **Direct Output Path Support (`Basemap.java`)**:
   - Added support for `--output=<path>` argument to write the generated `.pmtiles` file directly to a specified destination directory (e.g. `/out/[state]_basemap.pmtiles`).

## Building the Docker Image

The image is automatically built by `Extract-StateBaseMaps.ps1` if not already present. To build it manually:

```powershell
docker build -t protomaps-basemap-outdoor .
```

## Running

```powershell
docker run --rm `
    -v "M:\PointlessWaymarksPublications\osm:/tiles/data" `
    -v "M:\PointlessWaymarksPublications\pmtiles:/out" `
    protomaps-basemap-outdoor `
    --area=arizona `
    --output=/out/arizona_basemap.pmtiles `
    --bounds=-114.8166,31.3322,-109.0452,37.0043 `
    --download `
    --force
```
