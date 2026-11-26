<#
.SYNOPSIS
    Generates offline vector PMTiles basemaps and generates contours, hillshade, and 3D terrain-RGB for any contiguous US State or all states.

.DESCRIPTION
    Generates state-level PMTiles vector basemaps with two available modes:

    1. Mode "Build" (Default & Recommended):
       Builds state-level PMTiles vector basemaps directly from Geofabrik OpenStreetMap (.osm.pbf) extracts
       using a custom Protomaps Planetiler pipeline in Docker (image: protomaps-basemap-outdoor).
       Outdoor hiking, running, and mountain biking features (trails, paths, cycleways, tracks/dirt roads,
       trailheads, campsites, toilets, drinking water, peaks, shelters, picnic sites) are rendered starting
       at minzoom 8 so topo_style.json has complete control over their styling and visibility at wider zoom
       levels. Urban residential sidewalks are included starting at minzoom 11. Golf cart paths (tagged with
       golf=cartpath, golf:cartpath, golf:path, golf=path, or service=golf_cart) are isolated at minzoom 12
       and tagged as cartpaths so they receive subtle golf path styling instead of prominent trail styling.
       Source .osm.pbf extracts and auxiliary data (Natural Earth, water polygons, daylight landcover,
       Wikidata QRank) are cached in OsmDir (defaults to M:\PointlessWaymarksPublications\osm\sources)
       for fast repeated builds.

    2. Mode "Extract":
       Extracts state-level PMTiles vector basemaps from daily planet builds (https://build.protomaps.com)
       using HTTP range requests through protomaps/go-pmtiles inside Docker.
       Note: Upstream planet builds omit trails below zoom 13 and campgrounds/amenities below zoom 14.

    Unless -BaseMapOnly is specified, both modes automatically trigger ContoursAndShading.ps1 to generate:
      1. [state]_contours.pmtiles    (40-ft / 12.192m vector contour lines)
      2. [state]_hillshade.pmtiles   (Web Mercator raster hillshade)
      3. [state]_terrain_rgb.pmtiles (Mapbox Terrain-RGB encoded elevation for 3D terrain)

    Ensures all generated files are saved into OutputDir (defaults to M:\PointlessWaymarksPublications\pmtiles)
    and any files in the executing directory are automatically moved and cleaned up.

.PARAMETER States
    One or more state names or 2-letter postal codes (e.g. -States "Arizona", -States "AZ","UT","CO","NM").
    Use -States "All" to process all 48 contiguous US states + DC.

.PARAMETER Mode
    Operation mode: "Build" (default) or "Extract".
    - "Build" downloads Geofabrik .osm.pbf extracts and compiles custom PMTiles with trails, dirt roads,
      trailheads, campgrounds, toilets, drinking water, and peaks at minzoom 8, sidewalks at minzoom 11,
      and golf cart paths (including golf:path) at minzoom 12.
    - "Extract" clips directly from daily planet builds on build.protomaps.com via HTTP range requests.

.PARAMETER OutputDir
    Directory where .pmtiles files will be saved. Defaults to "M:\PointlessWaymarksPublications\pmtiles".

.PARAMETER OsmDir
    Directory for caching OpenStreetMap .osm.pbf files and auxiliary data (Natural Earth, water polygons,
    landcover, QRank). Defaults to "M:\PointlessWaymarksPublications\osm".

.PARAMETER DemDir
    Source directory containing .hgt DEM files for ContoursAndShading.ps1. Defaults to "M:\PointlessWaymarksPublications\dem".

.PARAMETER BaseMapOnly
    When specified, builds or extracts only the vector basemap and skips contour, hillshade, and 3D terrain-RGB generation.

.PARAMETER Date
    (Extract mode only) Protomaps build date in yyyyMMdd format. Defaults to today, automatically falling back
    to yesterday if today's build is not yet published.

.PARAMETER SourceUrl
    (Extract mode only) Optional custom PMTiles source URL. Overrides the -Date parameter.

.PARAMETER MaxZoom
    Optional maximum zoom level limit (e.g. 14 or 15). By default extracts all available zooms.

.PARAMETER Threads
    Number of parallel download threads (used in Extract mode). Default is 4.

.PARAMETER Overwrite
    Force re-building / re-downloading and overwriting existing .pmtiles files. Otherwise, existing files are skipped.

.PARAMETER DryRun
    Queries / verifies targets without downloading or building.

.PARAMETER Combined
    (Extract mode only) When specifying multiple states, extracts a single combined bounding-box PMTiles archive
    rather than separate files.

.PARAMETER List
    Prints all supported states, postal codes, and bounding boxes, then exits.

.EXAMPLE
    .\Extract-StateBaseMaps.ps1 -States "Arizona"
    Builds arizona_basemap.pmtiles (with trails & dirt roads visible at zoom 8+) and generates contours,
    hillshade, and terrain-rgb in M:\PointlessWaymarksPublications\pmtiles.

.EXAMPLE
    .\Extract-StateBaseMaps.ps1 -States "AZ", "UT", "CO", "NM"
    Builds outdoor vector basemaps, contours, hillshade, and terrain-rgb for each of the Four Corners states.

.EXAMPLE
    .\Extract-StateBaseMaps.ps1 -States "UT", "NM", "NV" -BaseMapOnly
    Builds only the vector basemaps for Utah, New Mexico, and Nevada, skipping contours and hillshades.

.EXAMPLE
    .\Extract-StateBaseMaps.ps1 -States "Arizona" -Mode Extract
    Extracts arizona_basemap.pmtiles directly from upstream build.protomaps.com daily build via range requests.

.EXAMPLE
    .\Extract-StateBaseMaps.ps1 -States "Washington" -DryRun
    Shows planned actions and parameters without downloading or building.
#>

[CmdletBinding()]
param(
    [Parameter(Position = 0, Mandatory = $false, ValueFromRemainingArguments = $true)]
    [string[]]$States,

    [Parameter(Mandatory = $false)]
    [ValidateSet("Build", "Extract")]
    [string]$Mode = "Build",

    [Parameter(Mandatory = $false)]
    [string]$OutputDir = "M:\PointlessWaymarksPublications\pmtiles",

    [Parameter(Mandatory = $false)]
    [string]$OsmDir = "M:\PointlessWaymarksPublications\osm",

    [Parameter(Mandatory = $false)]
    [string]$DemDir = "M:\PointlessWaymarksPublications\dem",

    [Parameter(Mandatory = $false)]
    [string]$Date,

    [Parameter(Mandatory = $false)]
    [string]$SourceUrl,

    [Parameter(Mandatory = $false)]
    [int]$MaxZoom = -1,

    [Parameter(Mandatory = $false)]
    [int]$Threads = 4,

    [Parameter(Mandatory = $false)]
    [switch]$Overwrite,

    [Parameter(Mandatory = $false)]
    [switch]$DryRun,

    [Parameter(Mandatory = $false)]
    [switch]$Combined,

    [Parameter(Mandatory = $false)]
    [switch]$BaseMapOnly,

    [Parameter(Mandatory = $false)]
    [double]$MaxStateMinutes = 120,

    [Parameter(Mandatory = $false)]
    [switch]$RebuildDocker,

    [Parameter(Mandatory = $false)]
    [switch]$List
)

# -----------------------------------------------------------------------------
# 1. State Bounding Box Lookup Table (48 Contiguous States + DC + AK/HI)
# Format: minLon,minLat,maxLon,maxLat (West, South, East, North)
# -----------------------------------------------------------------------------
$StateDatabase = [ordered]@{
    "AL" = @{ Name = "Alabama";              BBox = "-88.4732,30.2233,-84.8891,35.0080"; Contiguous = $true }
    "AZ" = @{ Name = "Arizona";              BBox = "-114.8166,31.3322,-109.0452,37.0043"; Contiguous = $true }
    "AR" = @{ Name = "Arkansas";             BBox = "-94.6179,33.0041,-89.6448,36.4996"; Contiguous = $true }
    "CA" = @{ Name = "California";           BBox = "-124.4820,32.5288,-114.1312,42.0095"; Contiguous = $true }
    "CO" = @{ Name = "Colorado";             BBox = "-109.0603,36.9924,-102.0415,41.0034"; Contiguous = $true }
    "CT" = @{ Name = "Connecticut";          BBox = "-73.7278,40.9801,-71.7870,42.0506"; Contiguous = $true }
    "DE" = @{ Name = "Delaware";             BBox = "-75.7887,38.4510,-75.0489,39.8390"; Contiguous = $true }
    "DC" = @{ Name = "District of Columbia"; BBox = "-77.1198,38.7916,-76.9094,38.9955"; Contiguous = $true }
    "FL" = @{ Name = "Florida";              BBox = "-87.6349,24.5231,-80.0314,31.0008"; Contiguous = $true }
    "GA" = @{ Name = "Georgia";              BBox = "-85.6052,30.3579,-80.8397,35.0007"; Contiguous = $true }
    "ID" = @{ Name = "Idaho";                BBox = "-117.2430,41.9881,-111.0436,49.0011"; Contiguous = $true }
    "IL" = @{ Name = "Illinois";             BBox = "-91.5131,36.9703,-87.4948,42.5085"; Contiguous = $true }
    "IN" = @{ Name = "Indiana";              BBox = "-88.0978,37.7717,-84.7846,41.7606"; Contiguous = $true }
    "IA" = @{ Name = "Iowa";                 BBox = "-96.6397,40.3756,-90.1401,43.5011"; Contiguous = $true }
    "KS" = @{ Name = "Kansas";               BBox = "-102.0517,36.9930,-94.5884,40.0032"; Contiguous = $true }
    "KY" = @{ Name = "Kentucky";             BBox = "-89.5715,36.4971,-81.9648,39.1475"; Contiguous = $true }
    "LA" = @{ Name = "Louisiana";            BBox = "-94.0431,28.9286,-88.8170,33.0195"; Contiguous = $true }
    "ME" = @{ Name = "Maine";                BBox = "-71.0839,42.9778,-66.9499,47.4597"; Contiguous = $true }
    "MD" = @{ Name = "Maryland";             BBox = "-79.4877,37.9117,-75.0489,39.7230"; Contiguous = $true }
    "MA" = @{ Name = "Massachusetts";        BBox = "-73.5081,41.2380,-69.9284,42.8866"; Contiguous = $true }
    "MI" = @{ Name = "Michigan";             BBox = "-90.4181,41.6961,-82.4135,48.2617"; Contiguous = $true }
    "MN" = @{ Name = "Minnesota";            BBox = "-97.2392,43.4994,-89.4918,49.3844"; Contiguous = $true }
    "MS" = @{ Name = "Mississippi";          BBox = "-91.6550,30.1739,-88.0979,34.9961"; Contiguous = $true }
    "MO" = @{ Name = "Missouri";             BBox = "-95.7747,35.9957,-89.0988,40.6136"; Contiguous = $true }
    "MT" = @{ Name = "Montana";              BBox = "-116.0500,44.3582,-104.0396,49.0014"; Contiguous = $true }
    "NE" = @{ Name = "Nebraska";             BBox = "-104.0535,39.9999,-95.3083,43.0017"; Contiguous = $true }
    "NV" = @{ Name = "Nevada";               BBox = "-120.0057,35.0019,-114.0396,42.0022"; Contiguous = $true }
    "NH" = @{ Name = "New Hampshire";        BBox = "-72.5572,42.6970,-70.7027,45.3054"; Contiguous = $true }
    "NJ" = @{ Name = "New Jersey";           BBox = "-75.5596,38.9285,-73.9025,41.3574"; Contiguous = $true }
    "NM" = @{ Name = "New Mexico";           BBox = "-109.0502,31.3323,-103.0020,37.0002"; Contiguous = $true }
    "NY" = @{ Name = "New York";             BBox = "-79.7622,40.4961,-71.8562,45.0159"; Contiguous = $true }
    "NC" = @{ Name = "North Carolina";        BBox = "-84.3219,33.8423,-75.4606,36.5881"; Contiguous = $true }
    "ND" = @{ Name = "North Dakota";          BBox = "-104.0489,45.9351,-96.5545,49.0005"; Contiguous = $true }
    "OH" = @{ Name = "Ohio";                 BBox = "-84.8202,38.4032,-80.5187,41.9775"; Contiguous = $true }
    "OK" = @{ Name = "Oklahoma";             BBox = "-103.0026,33.6158,-94.4307,37.0022"; Contiguous = $true }
    "OR" = @{ Name = "Oregon";               BBox = "-124.5662,41.9918,-116.4635,46.2920"; Contiguous = $true }
    "PA" = @{ Name = "Pennsylvania";         BBox = "-80.5199,39.7198,-74.6895,42.2699"; Contiguous = $true }
    "RI" = @{ Name = "Rhode Island";         BBox = "-71.8628,41.1463,-71.1206,42.0188"; Contiguous = $true }
    "SC" = @{ Name = "South Carolina";       BBox = "-83.3532,32.0346,-78.5420,35.2154"; Contiguous = $true }
    "SD" = @{ Name = "South Dakota";         BBox = "-104.0579,42.4796,-96.4365,45.9455"; Contiguous = $true }
    "TN" = @{ Name = "Tennessee";            BBox = "-90.3103,34.9829,-81.6469,36.6781"; Contiguous = $true }
    "TX" = @{ Name = "Texas";                BBox = "-106.6456,25.8373,-93.5083,36.5007"; Contiguous = $true }
    "UT" = @{ Name = "Utah";                 BBox = "-114.0529,36.9979,-109.0411,42.0016"; Contiguous = $true }
    "VT" = @{ Name = "Vermont";              BBox = "-73.4377,42.7269,-71.4646,45.0167"; Contiguous = $true }
    "VA" = @{ Name = "Virginia";             BBox = "-83.6754,36.5407,-75.2423,39.4660"; Contiguous = $true }
    "WA" = @{ Name = "Washington";           BBox = "-124.7626,45.5435,-116.9160,49.0025"; Contiguous = $true }
    "WV" = @{ Name = "West Virginia";        BBox = "-82.6447,37.2015,-77.7195,40.6388"; Contiguous = $true }
    "WI" = @{ Name = "Wisconsin";            BBox = "-92.8881,42.4919,-86.8054,47.0806"; Contiguous = $true }
    "WY" = @{ Name = "Wyoming";              BBox = "-111.0569,40.9947,-104.0522,45.0059"; Contiguous = $true }
    "AK" = @{ Name = "Alaska";               BBox = "-179.1489,51.2142,-129.9742,71.3652"; Contiguous = $false }
    "HI" = @{ Name = "Hawaii";               BBox = "-160.2471,18.9104,-154.8068,22.2355"; Contiguous = $false }
}

# -----------------------------------------------------------------------------
# Handle -List switch
# -----------------------------------------------------------------------------
if ($List) {
    Write-Host "`n=== Supported Contiguous US States (48 States + DC) ===" -ForegroundColor Cyan
    $tableData = foreach ($key in $StateDatabase.Keys) {
        $entry = $StateDatabase[$key]
        if ($entry.Contiguous) {
            [PSCustomObject]@{
                Code       = $key
                State      = $entry.Name
                BBox       = $entry.BBox
            }
        }
    }
    $tableData | Format-Table -AutoSize
    Write-Host "Non-contiguous (Available by code): AK (Alaska), HI (Hawaii)`n" -ForegroundColor DarkGray
    return
}

# -----------------------------------------------------------------------------
# 2. Check Docker Availability
# -----------------------------------------------------------------------------
try {
    $null = & docker info --format '{{.ServerVersion}}' 2>$null
    if ($LASTEXITCODE -ne 0) {
        throw "Docker is not running."
    }
}
catch {
    Write-Host "Error: Docker is either not installed or Docker Desktop is not running." -ForegroundColor Red
    Write-Host "Please start Docker Desktop and run this script again." -ForegroundColor Yellow
    return
}

# In Build mode, ensure custom protomaps-basemap-outdoor Docker image exists and is up to date
if ($Mode -eq "Build" -and -not $DryRun) {
    $imageExists = & docker images -q protomaps-basemap-outdoor 2>$null
    $dockerfileDir = Join-Path $PSScriptRoot "planetiler-basemap"
    $needsRebuild = -not $imageExists -or $RebuildDocker

    if ($imageExists -and -not $needsRebuild -and (Test-Path $dockerfileDir)) {
        try {
            $createdStr = (& docker inspect --format '{{.Created}}' protomaps-basemap-outdoor 2>$null)
            if ($createdStr) {
                $imageCreated = [DateTime]::Parse($createdStr).ToUniversalTime()
                $latestSource = Get-ChildItem -Path $dockerfileDir -Recurse -File |
                    Where-Object { $_.FullName -notmatch '[\\/](target|\.git)[\\/]' } |
                    Sort-Object LastWriteTimeUtc -Descending |
                    Select-Object -First 1
                if ($latestSource -and $latestSource.LastWriteTimeUtc -gt $imageCreated) {
                    Write-Host "Source file '$($latestSource.Name)' is newer than Docker image 'protomaps-basemap-outdoor' ($($latestSource.LastWriteTimeUtc.ToString('s')) > $($imageCreated.ToString('s'))). Auto-rebuilding..." -ForegroundColor Yellow
                    $needsRebuild = $true
                }
            }
        }
        catch { }
    }

    if ($needsRebuild) {
        if (Test-Path (Join-Path $dockerfileDir "Dockerfile")) {
            if ($RebuildDocker) {
                Write-Host "Rebuilding Docker image 'protomaps-basemap-outdoor' (-RebuildDocker specified)..." -ForegroundColor Cyan
            } elseif ($imageExists) {
                Write-Host "Rebuilding Docker image 'protomaps-basemap-outdoor' due to updated pipeline source files..." -ForegroundColor Cyan
            } else {
                Write-Host "Docker image 'protomaps-basemap-outdoor' not found." -ForegroundColor Yellow
                Write-Host "Building Docker image from $dockerfileDir..." -ForegroundColor Cyan
            }
            & docker build -t protomaps-basemap-outdoor "$dockerfileDir"
            if ($LASTEXITCODE -ne 0) {
                Write-Host "Error: Failed to build protomaps-basemap-outdoor Docker image." -ForegroundColor Red
                return
            }
            Write-Host "Successfully built protomaps-basemap-outdoor Docker image.`n" -ForegroundColor Green
        }
        else {
            Write-Host "Error: Docker image 'protomaps-basemap-outdoor' is required for Build mode, but Dockerfile not found at '$dockerfileDir'." -ForegroundColor Red
            return
        }
    }
}

# -----------------------------------------------------------------------------
# 3. Resolve Directories
# -----------------------------------------------------------------------------
if (-not (Test-Path $OutputDir)) {
    try {
        New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
    }
    catch {
        Write-Host "Warning: Could not create output directory '$OutputDir'. Falling back to current directory ($PWD)." -ForegroundColor Yellow
        $OutputDir = $PWD
    }
}
$absOutputDir = (Resolve-Path $OutputDir).Path

if (-not (Test-Path $OsmDir)) {
    try {
        New-Item -ItemType Directory -Path $OsmDir -Force | Out-Null
    }
    catch {
        Write-Host "Warning: Could not create OSM directory '$OsmDir'. Falling back to output directory ($absOutputDir)." -ForegroundColor Yellow
        $OsmDir = $absOutputDir
    }
}
$absOsmDir = (Resolve-Path $OsmDir).Path
$osmSourcesDir = Join-Path $absOsmDir "sources"
if (-not (Test-Path $osmSourcesDir)) {
    New-Item -ItemType Directory -Path $osmSourcesDir -Force | Out-Null
}

# Safety function: Ensures all target .pmtiles in executing directory are moved to output directory
function Move-HostBasemapFilesToOutputDir {
    param(
        [string]$TargetDir,
        [string[]]$TargetFileNames
    )
    if (-not (Test-Path $TargetDir) -or -not $TargetFileNames) { return }
    $targetResolved = (Resolve-Path $TargetDir).Path

    $searchDirs = @($PWD.Path)
    if ($PSScriptRoot -and (Test-Path $PSScriptRoot)) {
        $searchDirs += (Resolve-Path $PSScriptRoot).Path
    }
    $searchDirs = $searchDirs | Select-Object -Unique

    foreach ($sDir in $searchDirs) {
        if ($sDir -eq $targetResolved) { continue }
        foreach ($name in $TargetFileNames) {
            $sourceFile = Join-Path $sDir $name
            if (Test-Path $sourceFile) {
                $destFile = Join-Path $targetResolved $name
                Write-Host "  -> Moving $name from executing directory ($sDir) to output directory: $destFile" -ForegroundColor Cyan
                Move-Item -Path $sourceFile -Destination $destFile -Force
            }
        }
    }
}

# -----------------------------------------------------------------------------
# 3b. Download & Verify OpenStreetMap Extracts (with MD5 integrity check)
# -----------------------------------------------------------------------------
function Get-OsmExtractWithVerification {
    param(
        [string]$Slug,
        [string]$PbfFile,
        [string]$PrimaryUrl,
        [string]$FallbackUrl,
        [switch]$ForceOverwrite
    )

    $partFile = "$PbfFile.part"

    function Get-RemoteMd5([string]$url) {
        $md5Url = "$url.md5"
        try {
            $req = [System.Net.WebRequest]::Create($md5Url)
            $req.Timeout = 8000
            $resp = $req.GetResponse()
            $reader = [System.IO.StreamReader]::new($resp.GetResponseStream())
            $content = $reader.ReadToEnd().Trim()
            $reader.Close()
            $resp.Close()
            if ($content -match "^([a-fA-F0-9]{32})") {
                return $matches[1].ToLowerInvariant()
            }
        }
        catch {
            # Network issue or 404
        }
        return $null
    }

    function Get-LocalMd5([string]$filePath) {
        if (-not (Test-Path $filePath)) { return $null }
        return (Get-FileHash -Path $filePath -Algorithm MD5).Hash.ToLowerInvariant()
    }

    # If file exists, verify integrity against remote MD5
    if (Test-Path $PbfFile) {
        $remoteMd5 = Get-RemoteMd5 $PrimaryUrl
        if (-not $remoteMd5) { $remoteMd5 = Get-RemoteMd5 $FallbackUrl }

        if ($remoteMd5) {
            $localMd5 = Get-LocalMd5 $PbfFile
            if ($localMd5 -eq $remoteMd5) {
                $mb = [math]::Round((Get-Item $PbfFile).Length / 1MB, 1)
                Write-Host "  -> Verified existing OSM extract ($mb MB, MD5: $localMd5): $PbfFile" -ForegroundColor DarkGray
                return $true
            }
            else {
                Write-Host "  -> Warning: Existing OSM extract MD5 mismatch (expected $remoteMd5, found $localMd5). Corrupted or outdated - re-downloading..." -ForegroundColor Yellow
                Remove-Item $PbfFile -Force -ErrorAction SilentlyContinue
            }
        }
        elseif (-not $ForceOverwrite) {
            if ((Get-Item $PbfFile).Length -gt 1MB) {
                $mb = [math]::Round((Get-Item $PbfFile).Length / 1MB, 1)
                Write-Host "  -> Using existing OSM extract ($mb MB): $PbfFile" -ForegroundColor DarkGray
                return $true
            }
            else {
                Write-Host "  -> Existing OSM extract is suspiciously small (< 1 MB). Re-downloading..." -ForegroundColor Yellow
                Remove-Item $PbfFile -Force -ErrorAction SilentlyContinue
            }
        }
        else {
            # ForceOverwrite specified and remote MD5 could not be fetched
            Remove-Item $PbfFile -Force -ErrorAction SilentlyContinue
        }
    }

    if (Test-Path $partFile) { Remove-Item $partFile -Force -ErrorAction SilentlyContinue }

    # Attempt download from Primary URL, then Fallback URL
    $urlsToTry = @($PrimaryUrl, $FallbackUrl) | Select-Object -Unique
    $downloadSuccess = $false

    foreach ($url in $urlsToTry) {
        Write-Host "  -> Downloading OpenStreetMap extract for $Slug..." -ForegroundColor Cyan
        Write-Host "     URL: $url" -ForegroundColor DarkGray

        $expectedMd5 = Get-RemoteMd5 $url

        # Download directly to .part (no -C - to prevent corrupt chunk splicing across daily builds)
        & curl.exe -L --fail --retry 3 --retry-delay 2 -o "$partFile" "$url"
        if ($LASTEXITCODE -eq 0 -and (Test-Path $partFile) -and (Get-Item $partFile).Length -gt 1MB) {
            if ($expectedMd5) {
                Write-Host "     Verifying MD5 checksum..." -ForegroundColor DarkGray
                $actualMd5 = Get-LocalMd5 $partFile
                if ($actualMd5 -ne $expectedMd5) {
                    Write-Host "     MD5 mismatch for $url! Expected $expectedMd5, got $actualMd5. Retrying..." -ForegroundColor Red
                    Remove-Item $partFile -Force -ErrorAction SilentlyContinue
                    continue
                }
                Write-Host "     MD5 verified: $actualMd5" -ForegroundColor Green
            }

            Move-Item -Path $partFile -Destination $PbfFile -Force
            $downloadSuccess = $true
            break
        }
        else {
            if (Test-Path $partFile) { Remove-Item $partFile -Force -ErrorAction SilentlyContinue }
            Write-Host "     Download failed from $url. Trying fallback..." -ForegroundColor Yellow
        }
    }

    if (-not $downloadSuccess -or -not (Test-Path $PbfFile)) {
        Write-Host "  -> Error: Failed to download a valid OSM extract for $Slug." -ForegroundColor Red
        return $false
    }

    $pbfMB = [math]::Round((Get-Item $PbfFile).Length / 1MB, 1)
    Write-Host "  -> OSM extract ready ($pbfMB MB): $PbfFile" -ForegroundColor Green
    return $true
}

# -----------------------------------------------------------------------------
# 4. Resolve Protomaps Source Build URL (Extract Mode Only)
# -----------------------------------------------------------------------------
function Resolve-ProtomapsSourceUrl {
    param([string]$explicitUrl, [string]$explicitDate)

    if ($explicitUrl) {
        return $explicitUrl
    }

    if ($explicitDate) {
        return "https://build.protomaps.com/$explicitDate.pmtiles"
    }

    # Check if today's daily build is ready; fallback to yesterday if not yet published
    $todayStr = (Get-Date).ToString("yyyyMMdd")
    $todayUrl = "https://build.protomaps.com/$todayStr.pmtiles"

    try {
        $req = [System.Net.WebRequest]::Create($todayUrl)
        $req.Method = "HEAD"
        $req.Timeout = 4000
        $resp = $req.GetResponse()
        $resp.Close()
        return $todayUrl
    }
    catch {
        $yesterdayStr = (Get-Date).AddDays(-1).ToString("yyyyMMdd")
        return "https://build.protomaps.com/$yesterdayStr.pmtiles"
    }
}

if ($Mode -eq "Extract") {
    $resolvedSourceUrl = Resolve-ProtomapsSourceUrl -explicitUrl $SourceUrl -explicitDate $Date
    Write-Host "Mode            : Extract (from daily global planet build)" -ForegroundColor Cyan
    Write-Host "Source Build URL: $resolvedSourceUrl" -ForegroundColor Cyan
}
else {
    Write-Host "Mode            : Build (direct from Geofabrik OpenStreetMap extracts with outdoor minzoom 8)" -ForegroundColor Cyan
    Write-Host "OSM Sources Dir : $osmSourcesDir" -ForegroundColor Cyan
}
Write-Host "Output Directory: $absOutputDir" -ForegroundColor Cyan

# -----------------------------------------------------------------------------
# 5. Resolve Selected States
# -----------------------------------------------------------------------------
if (-not $States -or $States.Count -eq 0) {
    Write-Host "`nNo state specified. You can specify state names, postal codes, or 'All'." -ForegroundColor Yellow
    Write-Host "Example: .\Extract-StateBaseMaps.ps1 -States Arizona" -ForegroundColor Yellow
    Write-Host "Example: .\Extract-StateBaseMaps.ps1 -States AZ, UT, CO, NM" -ForegroundColor Yellow
    Write-Host "Example: .\Extract-StateBaseMaps.ps1 -States All" -ForegroundColor Yellow
    Write-Host "Use -List to see all states and bounding boxes.`n" -ForegroundColor DarkGray
    return
}

# Flatten input list (handles comma-separated strings like "AZ, UT" or space-separated tokens)
$flattenedStates = @()
foreach ($s in $States) {
    if ($s.Contains(",")) {
        $parts = $s.Split(',')
        foreach ($p in $parts) {
            if (-not [string]::IsNullOrWhiteSpace($p)) { $flattenedStates += $p.Trim() }
        }
    }
    elseif (-not [string]::IsNullOrWhiteSpace($s)) {
        $flattenedStates += $s.Trim()
    }
}

# Expand "ALL" or "CONTIGUOUS"
$isAll = $false
foreach ($s in $flattenedStates) {
    if ($s.ToUpperInvariant() -in @("ALL", "CONTIGUOUS", "CONUS", "LOWER48")) {
        $isAll = $true
        break
    }
}

$selectedEntries = [System.Collections.Generic.List[PSCustomObject]]::new()

if ($isAll) {
    foreach ($key in $StateDatabase.Keys) {
        $entry = $StateDatabase[$key]
        if ($entry.Contiguous) {
            $selectedEntries.Add([PSCustomObject]@{
                Code = $key
                Name = $entry.Name
                BBox = $entry.BBox
            })
        }
    }
}
else {
    foreach ($item in $flattenedStates) {
        $trimmed = $item.Trim()
        $foundKey = $null

        # Try match by 2-letter Code
        if ($StateDatabase.Contains($trimmed.ToUpperInvariant())) {
            $foundKey = $trimmed.ToUpperInvariant()
        }
        else {
            # Try match by Full Name (case-insensitive)
            foreach ($k in $StateDatabase.Keys) {
                if ($StateDatabase[$k].Name.Equals($trimmed, [System.StringComparison]::OrdinalIgnoreCase)) {
                    $foundKey = $k
                    break
                }
            }
        }

        if ($foundKey) {
            $entry = $StateDatabase[$foundKey]
            $selectedEntries.Add([PSCustomObject]@{
                Code = $foundKey
                Name = $entry.Name
                BBox = $entry.BBox
            })
        }
        else {
            Write-Host "Warning: Unrecognized state '$trimmed'. Skipping (use -List to view all states)." -ForegroundColor Yellow
        }
    }
}

if ($selectedEntries.Count -eq 0) {
    Write-Host "Error: No valid states selected for processing." -ForegroundColor Red
    return
}

# -----------------------------------------------------------------------------
# 6. Extraction & Build Execution
# -----------------------------------------------------------------------------

# Helper function to sanitize name into snake_case filename
function Get-SnakeCaseName ([string]$str) {
    return ($str.ToLowerInvariant() -replace '[^a-z0-9]+', '_').Trim('_')
}

$targetBasemapNames = [System.Collections.Generic.List[string]]::new()
if ($Combined -and $selectedEntries.Count -gt 1 -and $Mode -eq "Extract") {
    $nameParts = @()
    foreach ($item in $selectedEntries) {
        $nameParts += $item.Code.ToLowerInvariant()
    }
    $targetBasemapNames.Add((($nameParts -join "_") + "_basemap.pmtiles"))
}
else {
    foreach ($item in $selectedEntries) {
        $targetBasemapNames.Add(((Get-SnakeCaseName $item.Name) + "_basemap.pmtiles"))
    }
}

# Safeguard 1: Move any previously created basemap files from the executing directory to the output directory
Move-HostBasemapFilesToOutputDir -TargetDir $absOutputDir -TargetFileNames $targetBasemapNames

$results = [System.Collections.Generic.List[PSCustomObject]]::new()
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()

try {
    if ($Combined -and $selectedEntries.Count -gt 1) {
        if ($Mode -eq "Build") {
            Write-Host "`nNotice: -Combined across multiple states is designed for -Mode Extract against the global planet archive." -ForegroundColor Yellow
            Write-Host "        In Build mode, building individual state vector maps with full outdoor zoom level 8...`n" -ForegroundColor Yellow
        }
        else {
            # Mode = "Extract" with Combined bounding box
            $minLons = @(); $minLats = @(); $maxLons = @(); $maxLats = @()
            $nameParts = @()
            foreach ($item in $selectedEntries) {
                $pts = $item.BBox.Split(',') | ForEach-Object { [double]$_ }
                $minLons += $pts[0]; $minLats += $pts[1]; $maxLons += $pts[2]; $maxLats += $pts[3]
                $nameParts += $item.Code.ToLowerInvariant()
            }

            $combinedBbox = "{0},{1},{2},{3}" -f `
                (($minLons | Measure-Object -Minimum).Minimum), `
                (($minLats | Measure-Object -Minimum).Minimum), `
                (($maxLons | Measure-Object -Maximum).Maximum), `
                (($maxLats | Measure-Object -Maximum).Maximum)

            $combinedName = ($nameParts -join "_") + "_basemap.pmtiles"
            $destFile = Join-Path $absOutputDir $combinedName

            Write-Host "`n=== Extracting Combined Region: $($selectedEntries.Name -join ', ') ===" -ForegroundColor Cyan
            Write-Host "Bounding Box: $combinedBbox"
            Write-Host "Target File : $combinedName"

            $dockerArgs = @(
                "run", "--rm",
                "-v", "${absOutputDir}:/data",
                "protomaps/go-pmtiles", "extract",
                $resolvedSourceUrl,
                "/data/$combinedName",
                "--bbox=$combinedBbox",
                "--download-threads=$Threads"
            )
            if ($MaxZoom -gt 0) { $dockerArgs += "--maxzoom=$MaxZoom" }
            if ($DryRun) { $dockerArgs += "--dry-run" }

            if ((Test-Path $destFile) -and -not $Overwrite -and -not $DryRun) {
                Write-Host "Skipping: $combinedName already exists (use -Overwrite to replace)." -ForegroundColor Yellow
                $results.Add([PSCustomObject]@{ Target = $combinedName; Status = "Skipped (Exists)"; SizeMB = [math]::Round((Get-Item $destFile).Length / 1MB, 1) })
            }
            else {
                & docker @dockerArgs
                if ($LASTEXITCODE -eq 0) {
                    $size = if (Test-Path $destFile) { [math]::Round((Get-Item $destFile).Length / 1MB, 1) } else { 0 }
                    $results.Add([PSCustomObject]@{ Target = $combinedName; Status = "Success"; SizeMB = $size })
                }
                else {
                    $results.Add([PSCustomObject]@{ Target = $combinedName; Status = "Failed"; SizeMB = 0 })
                }
            }
        }
    }

    # Process states individually (all states in Build mode, or non-combined in Extract mode)
    if (-not ($Combined -and $selectedEntries.Count -gt 1 -and $Mode -eq "Extract")) {
        $totalCount = $selectedEntries.Count
        $idx = 0

        foreach ($item in $selectedEntries) {
            $idx++
            $snakeName = (Get-SnakeCaseName $item.Name) + "_basemap.pmtiles"
            $destFile = Join-Path $absOutputDir $snakeName

            Write-Host "`n[$idx/$totalCount] Processing $($item.Name) ($($item.Code))..." -ForegroundColor Cyan
            Write-Host "  Bounding Box: $($item.BBox)" -ForegroundColor DarkGray
            Write-Host "  Target File : $snakeName" -ForegroundColor DarkGray

            if ((Test-Path $destFile) -and -not $Overwrite -and -not $DryRun) {
                $existingMB = [math]::Round((Get-Item $destFile).Length / 1MB, 1)
                Write-Host "  -> Skipping: Already exists ($existingMB MB). Pass -Overwrite to re-build." -ForegroundColor Yellow
                $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Skipped (Exists)"; SizeMB = $existingMB })
                continue
            }

            if ($Mode -eq "Build") {
                $slug = $item.Name.ToLowerInvariant().Replace(' ', '-')
                $pbfFile = Join-Path $osmSourcesDir "$slug.osm.pbf"
                $pbfUrl = "https://download.geofabrik.de/north-america/us/$slug/$slug-latest.osm.pbf"
                $fallbackUrl = "https://download.geofabrik.de/north-america/us/$slug-latest.osm.pbf"

                if ($DryRun) {
                    Write-Host "  [DryRun] Would verify/download OSM extract: $pbfUrl -> $pbfFile" -ForegroundColor DarkGray
                    Write-Host "  [DryRun] Would run protomaps-basemap-outdoor container to build $destFile" -ForegroundColor DarkGray
                    $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Dry-Run OK"; SizeMB = "-" })
                    continue
                }

                # If -Overwrite, remove existing target PMTiles basemap before re-generating
                if ($Overwrite -and (Test-Path $destFile)) {
                    Remove-Item $destFile -Force -ErrorAction SilentlyContinue
                }

                # Download and verify PBF extract (with MD5 integrity check)
                $downloadOk = Get-OsmExtractWithVerification -Slug $slug -PbfFile $pbfFile -PrimaryUrl $pbfUrl -FallbackUrl $fallbackUrl -ForceOverwrite:$Overwrite
                if (-not $downloadOk) {
                    $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Failed (OSM Download)"; SizeMB = 0 })
                    continue
                }

                Write-Host "  -> Building PMTiles basemap with Planetiler (outdoor minzoom 8, sidewalks minzoom 11)..." -ForegroundColor Cyan
                $dockerArgs = @(
                    "run", "--rm",
                    "-v", "${absOsmDir}:/tiles/data",
                    "-v", "${absOutputDir}:/out",
                    "protomaps-basemap-outdoor",
                    "--area=$slug",
                    "--output=/out/$snakeName",
                    "--bounds=$($item.BBox)",
                    "--download",
                    "--force",
                    "--osm-lazy-reads=false"
                )
                if ($MaxZoom -gt 0) { $dockerArgs += "--maxzoom=$MaxZoom" }

                & docker @dockerArgs

                if ($LASTEXITCODE -eq 0 -and (Test-Path $destFile)) {
                    $mb = [math]::Round((Get-Item $destFile).Length / 1MB, 1)
                    Write-Host "  -> Successfully built $snakeName ($mb MB)." -ForegroundColor Green
                    $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Created"; SizeMB = $mb })
                }
                else {
                    Write-Host "  -> Error: Planetiler build failed for $($item.Name)." -ForegroundColor Red
                    $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Failed"; SizeMB = 0 })
                }
            }
            else {
                # Mode -eq "Extract" (original go-pmtiles extract flow)
                $dockerArgs = @(
                    "run", "--rm",
                    "-v", "${absOutputDir}:/data",
                    "protomaps/go-pmtiles", "extract",
                    $resolvedSourceUrl,
                    "/data/$snakeName",
                    "--bbox=$($item.BBox)",
                    "--download-threads=$Threads"
                )
                if ($MaxZoom -gt 0) { $dockerArgs += "--maxzoom=$MaxZoom" }
                if ($DryRun) { $dockerArgs += "--dry-run" }

                & docker @dockerArgs

                if ($LASTEXITCODE -eq 0) {
                    if ($DryRun) {
                        Write-Host "  -> Dry-run completed." -ForegroundColor Green
                        $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Dry-Run OK"; SizeMB = "-" })
                    }
                    elseif (Test-Path $destFile) {
                        $mb = [math]::Round((Get-Item $destFile).Length / 1MB, 1)
                        Write-Host "  -> Successfully extracted ($mb MB)." -ForegroundColor Green
                        $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Created"; SizeMB = $mb })
                    }
                    else {
                        $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Success"; SizeMB = "-" })
                    }
                }
                else {
                    Write-Host "  -> Error: Docker extraction failed for $($item.Name)." -ForegroundColor Red
                    $results.Add([PSCustomObject]@{ State = $item.Name; Code = $item.Code; File = $snakeName; Status = "Failed"; SizeMB = 0 })
                }
            }
        }
    }
}
finally {
    # Safeguard 2: Ensure any generated basemaps are in OutputDir and cleaned up from executing directory
    Move-HostBasemapFilesToOutputDir -TargetDir $absOutputDir -TargetFileNames $targetBasemapNames
}

$stopwatch.Stop()
$elapsed = $stopwatch.Elapsed

# -----------------------------------------------------------------------------
# 7. Final Summary Table
# -----------------------------------------------------------------------------
Write-Host "`n=== Base Map Generation Summary (Elapsed: $($elapsed.ToString('mm\:ss')) ) ===" -ForegroundColor Cyan
$results | Format-Table -AutoSize
Write-Host "Files saved in: $absOutputDir`n" -ForegroundColor DarkGray

# -----------------------------------------------------------------------------
# 8. Contours, Hillshade, and 3D Terrain-RGB Generation (ContoursAndShading.ps1)
# -----------------------------------------------------------------------------
if (-not $BaseMapOnly) {
    $candidates = @(
        (Join-Path $PSScriptRoot "ContoursAndShading.ps1"),
        (Join-Path $PWD "ContoursAndShading.ps1"),
        (Join-Path $absOutputDir "ContoursAndShading.ps1")
    )
    $contoursScript = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1

    if ($contoursScript) {
        Write-Host "`n=================================================================" -ForegroundColor Cyan
        Write-Host " Generating Contours, Hillshade & Terrain-RGB (ContoursAndShading.ps1)" -ForegroundColor Cyan
        Write-Host "=================================================================" -ForegroundColor Cyan

        $stateCodes = @($selectedEntries.Code)
        $csParams = @{
            States          = $stateCodes
            OutputDir       = $absOutputDir
            DemDir          = $DemDir
            MaxStateMinutes = $MaxStateMinutes
        }
        if ($Overwrite) { $csParams["Overwrite"] = $true }
        if ($DryRun)    { $csParams["DryRun"] = $true }

        Write-Host "Invoking $contoursScript for states: $($stateCodes -join ', ')...`n" -ForegroundColor DarkGray
        & $contoursScript @csParams
    }
    else {
        Write-Host "`nNote: ContoursAndShading.ps1 was not found. Elevation layers skipped." -ForegroundColor Yellow
        Write-Host "Looked in: $($candidates -join '; ')" -ForegroundColor DarkGray
    }
}
else {
    Write-Host "`n-BaseMapOnly specified: Skipping contour, hillshade, and 3D terrain-RGB generation." -ForegroundColor DarkGray
}
