// MapLibre GL JS Map with Observer Pin, Draggable Direction Arrow & FOV Sector for PointedHorizons
// Prepared with first-class PMTiles protocol support
(function () {
    window.pointedMap = window.pointedMap || {};

    let map = null;
    let mapContainerElement = null;
    let pendingPmTilesConfig = null;
    let observerMarker = null;
    let arrowHandleMarker = null;
    let farthestVisibleDot = null;
    let isLoaded = false;

    let currentLat = 32.4431;
    let currentLon = -110.7884; // Default Mount Lemmon, AZ
    let currentBearing = 270;   // Looking West towards Tucson / Catalina valleys
    let currentFov = 90;

    let onLocationPickedCb = null;
    let onDirectionChangedCb = null;

    let isInteractingWithHandle = false;
    let isInteractingWithObserver = false;
    let pendingFarthestUpdate = null;
    let activeTerrainSourceId = null;

    // Register PMTiles protocol on maplibregl if available
    function registerPmtiles() {
        if (typeof window !== 'undefined' && window.pmtiles && window.maplibregl) {
            try {
                if (!window.pointedMap._pmtilesRegistered) {
                    const protocol = new window.pmtiles.Protocol();
                    window.maplibregl.addProtocol("pmtiles", protocol.tile);
                    window.pointedMap.pmtilesProtocol = protocol;
                    window.pointedMap._pmtilesRegistered = true;
                }
            } catch (e) {
                console.warn("PMTiles protocol registration:", e);
            }
        }
    }
    registerPmtiles();

    // Built-in POI custom symbols for default topo style (campsite tent, universal restroom, drinking water tap)
    const RESTROOM_SVG = '<svg xmlns="http://www.w3.org/2000/svg" width="32" height="32" viewBox="0 0 32 32"><circle cx="16" cy="16" r="14" fill="#475569" stroke="#ffffff" stroke-width="2"/><circle cx="11.5" cy="8.5" r="2.2" fill="#ffffff"/><path d="M8.5 12 C8.5 11.5 9 11 9.5 11 H13.5 C14 11 14.5 11.5 14.5 12 V17.5 H13.5 V24 H10 V17.5 H8.5 Z" fill="#ffffff"/><line x1="16" y1="8" x2="16" y2="24" stroke="#94a3b8" stroke-width="1"/><circle cx="20.5" cy="8.5" r="2.2" fill="#ffffff"/><path d="M18.5 11 H22.5 C23 11 23.5 11.5 23.5 12 L24.5 18 H22.5 V24 H18.5 V18 H16.5 L17.5 12 C17.5 11.5 18 11 18.5 11 Z" fill="#ffffff"/></svg>';
    const CAMPSITE_SVG = '<svg xmlns="http://www.w3.org/2000/svg" width="32" height="32" viewBox="0 0 32 32"><circle cx="16" cy="16" r="14" fill="#15803d" stroke="#ffffff" stroke-width="2"/><path d="M16 7 L6 23 L10 23 L16 14 L22 23 L26 23 Z" fill="#ffffff"/><polygon points="16,14 12,23 20,23" fill="#15803d"/><line x1="16" y1="7" x2="16" y2="23" stroke="#ffffff" stroke-width="1.2"/></svg>';
    const DRINKING_WATER_SVG = '<svg xmlns="http://www.w3.org/2000/svg" width="32" height="32" viewBox="0 0 32 32"><circle cx="16" cy="16" r="14" fill="#0284c7" stroke="#ffffff" stroke-width="2"/><rect x="6" y="13" width="7" height="3" rx="0.5" fill="#ffffff"/><rect x="10" y="9" width="6" height="2.5" rx="0.5" fill="#ffffff"/><path d="M12 10 V13 H18 C19.5 13 21 14.5 21 16 V18 H18 V16 C18 15.5 17.5 15 17 15 H12" fill="#ffffff"/><path d="M19.5 20.5 C19.5 20.5 21.5 23 21.5 24 C21.5 25.1 20.6 26 19.5 26 C18.4 26 17.5 25.1 17.5 24 C17.5 23 19.5 20.5 19.5 20.5 Z" fill="#ffffff"/></svg>';

    const CUSTOM_MAP_ICONS = {
        'campsite': CAMPSITE_SVG,
        'camp_site': CAMPSITE_SVG,
        'toilets': RESTROOM_SVG,
        'toilet': RESTROOM_SVG,
        'restroom': RESTROOM_SVG,
        'bathroom': RESTROOM_SVG,
        'washroom': RESTROOM_SVG,
        'wc': RESTROOM_SVG,
        'drinking-water': DRINKING_WATER_SVG,
        'drinking_water': DRINKING_WATER_SVG
    };

    function registerSingleIcon(targetMap, id) {
        if (!targetMap || targetMap.hasImage(id) || !CUSTOM_MAP_ICONS[id]) return;
        const svg = CUSTOM_MAP_ICONS[id];
        const img = new Image(32, 32);
        img.onload = () => {
            if (!targetMap.hasImage(id)) {
                try {
                    targetMap.addImage(id, img, { pixelRatio: 1 });
                } catch (e) { }
            }
        };
        img.src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg);
    }

    function registerCustomMapIcons(targetMap) {
        if (!targetMap) return;
        for (const id in CUSTOM_MAP_ICONS) {
            registerSingleIcon(targetMap, id);
        }
    }

    // Generous optimistic constant for human line-of-sight limit on Earth
    const SIGHT_LIMIT_KM = 300.0;

    // Contiguous United States (CONUS) approximate bounding box with small buffer
    const CONUS_SOUTH = 24.0;
    const CONUS_NORTH = 50.5;
    const CONUS_WEST = -126.0;
    const CONUS_EAST = -66.0;

    function clampToConus(lat, lon) {
        const cLat = Math.max(CONUS_SOUTH, Math.min(CONUS_NORTH, lat));
        const cLon = Math.max(CONUS_WEST, Math.min(CONUS_EAST, lon));
        return [cLat, cLon];
    }

    function toRad(deg) { return (deg * Math.PI) / 180; }
    function toDeg(rad) { return (rad * 180) / Math.PI; }

    function normalizeAngle(a) {
        a = a % 360;
        if (a < 0) a += 360;
        return a;
    }

    // Projects a destination lat/lon given start point, distance (km), and bearing (degrees)
    function projectLatLng(lat, lon, distanceKm, bearingDeg) {
        const R = 6371; // Earth radius in km
        const dByR = distanceKm / R;
        const bRad = toRad(bearingDeg);
        const latRad = toRad(lat);
        const lonRad = toRad(lon);

        const lat2 = Math.asin(Math.sin(latRad) * Math.cos(dByR) + Math.cos(latRad) * Math.sin(dByR) * Math.cos(bRad));
        const lon2 = lonRad + Math.atan2(Math.sin(bRad) * Math.sin(dByR) * Math.cos(latRad), Math.cos(dByR) - Math.sin(latRad) * Math.sin(lat2));

        return [toDeg(lat2), toDeg(lon2)];
    }

    // Generates dense points along a great circle ray to eliminate Mercator projection curvature divergence
    function generateRayPath(lat, lon, distanceKm, bearingDeg, stepKm = 2.0) {
        const pts = [[lat, lon]];
        const steps = Math.ceil(distanceKm / stepKm);
        for (let i = 1; i <= steps; i++) {
            const d = Math.min(i * stepKm, distanceKm);
            pts.push(projectLatLng(lat, lon, d, bearingDeg));
        }
        return pts;
    }

    // Computes bearing in degrees from point A to point B
    function computeBearing(lat1, lon1, lat2, lon2) {
        const y = Math.sin(toRad(lon2 - lon1)) * Math.cos(toRad(lat2));
        const x = Math.cos(toRad(lat1)) * Math.sin(toRad(lat2)) -
                  Math.sin(toRad(lat1)) * Math.cos(toRad(lat2)) * Math.cos(toRad(lon2 - lon1));
        return normalizeAngle(toDeg(Math.atan2(y, x)));
    }

    // Dynamic distance for visual arrow handle based on zoom
    function getArrowDistanceKm() {
        if (!map) return 6;
        const zoom = map.getZoom();
        return Math.max(0.2, 6000 / Math.pow(2, zoom));
    }

    function clearFarthestVisibleLine() {
        pendingFarthestUpdate = null;
        if (farthestVisibleDot) {
            farthestVisibleDot.remove();
            farthestVisibleDot = null;
        }
        if (map && isLoaded && map.getSource('farthest-line-source')) {
            map.getSource('farthest-line-source').setData({
                type: "Feature",
                geometry: {
                    type: "LineString",
                    coordinates: []
                }
            });
        }
    }

    function updateArrowAndSector(updateHandlePos = true) {
        if (!map || !observerMarker) return;

        const distKm = getArrowDistanceKm();
        const tipPos = projectLatLng(currentLat, currentLon, distKm, currentBearing); // [lat, lon]

        // 1. Update Direction of View Line (Dashed sight limit line across 300 km)
        const sightPoints = generateRayPath(currentLat, currentLon, SIGHT_LIMIT_KM, currentBearing, 2.0);
        const sightCoords = sightPoints.map(pt => [pt[1], pt[0]]); // [lng, lat]

        if (isLoaded && map.getSource('direction-line-source')) {
            map.getSource('direction-line-source').setData({
                type: "Feature",
                geometry: {
                    type: "LineString",
                    coordinates: sightCoords
                }
            });
        }

        // 2. Update Arrowhead polygon behind the handle
        const leftWing = projectLatLng(tipPos[0], tipPos[1], distKm * 0.22, normalizeAngle(currentBearing + 155));
        const rightWing = projectLatLng(tipPos[0], tipPos[1], distKm * 0.22, normalizeAngle(currentBearing - 155));
        const arrowCoords = [[
            [tipPos[1], tipPos[0]],
            [leftWing[1], leftWing[0]],
            [rightWing[1], rightWing[0]],
            [tipPos[1], tipPos[0]]
        ]];

        if (isLoaded && map.getSource('arrowhead-source')) {
            map.getSource('arrowhead-source').setData({
                type: "Feature",
                geometry: {
                    type: "Polygon",
                    coordinates: arrowCoords
                }
            });
        }

        // 3. Update Draggable Rotation Handle Marker at arrow tip
        if (!arrowHandleMarker) {
            const handleEl = document.createElement('div');
            handleEl.className = 'pointed-arrow-handle';
            handleEl.style.boxSizing = 'border-box';
            handleEl.style.width = '32px';
            handleEl.style.height = '32px';
            handleEl.style.margin = '0';
            handleEl.style.background = '#0284C7';
            handleEl.style.border = '3px solid #FFFFFF';
            handleEl.style.borderRadius = '50%';
            handleEl.style.display = 'flex';
            handleEl.style.alignItems = 'center';
            handleEl.style.justifyContent = 'center';
            handleEl.style.boxShadow = '0 3px 8px rgba(0,0,0,0.45)';
            handleEl.style.cursor = 'grab';
            handleEl.style.pointerEvents = 'auto';
            handleEl.innerHTML = `
                <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#FFFFFF" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" style="pointer-events:none;">
                    <path d="M21.5 2v6h-6M21.34 15.57a10 10 0 1 1-.57-8.38l5.67-5.67"/>
                </svg>`;

            handleEl.addEventListener('mousedown', function () {
                isInteractingWithHandle = true;
                clearFarthestVisibleLine();
            });
            handleEl.addEventListener('touchstart', function () {
                isInteractingWithHandle = true;
                clearFarthestVisibleLine();
            });

            arrowHandleMarker = new window.maplibregl.Marker({
                element: handleEl,
                draggable: true
            })
            .setLngLat([tipPos[1], tipPos[0]])
            .addTo(map);

            arrowHandleMarker.on('dragstart', function () {
                isInteractingWithHandle = true;
                clearFarthestVisibleLine();
                handleEl.style.cursor = 'grabbing';
            });

            arrowHandleMarker.on('drag', function () {
                isInteractingWithHandle = true;
                clearFarthestVisibleLine();
                const pos = arrowHandleMarker.getLngLat();
                currentBearing = Math.round(computeBearing(currentLat, currentLon, pos.lat, pos.lng) * 10) / 10;
                updateArrowAndSector(false); // Don't call setLngLat on handle while dragging

                if (onDirectionChangedCb) {
                    onDirectionChangedCb(currentBearing);
                }
            });

            arrowHandleMarker.on('dragend', function () {
                handleEl.style.cursor = 'grab';
                const pos = arrowHandleMarker.getLngLat();
                currentBearing = Math.round(computeBearing(currentLat, currentLon, pos.lat, pos.lng) * 10) / 10;
                updateArrowAndSector(true);

                if (onDirectionChangedCb) {
                    onDirectionChangedCb(currentBearing);
                }

                // Prevent trailing click events from moving observer location
                setTimeout(() => {
                    isInteractingWithHandle = false;
                }, 300);
            });
        } else if (updateHandlePos) {
            arrowHandleMarker.setLngLat([tipPos[1], tipPos[0]]);
        }

        // 4. Update Field Of View Translucent Sector Wedge
        const sectorPoints = [[currentLon, currentLat]];
        const halfFov = currentFov / 2;
        const steps = 16;
        for (let i = 0; i <= steps; i++) {
            const angle = normalizeAngle((currentBearing - halfFov) + (i / steps) * currentFov);
            const p = projectLatLng(currentLat, currentLon, distKm * 1.5, angle);
            sectorPoints.push([p[1], p[0]]); // [lng, lat]
        }
        sectorPoints.push([currentLon, currentLat]);

        if (isLoaded && map.getSource('fov-source')) {
            map.getSource('fov-source').setData({
                type: "Feature",
                geometry: {
                    type: "Polygon",
                    coordinates: [sectorPoints]
                }
            });
        }
    }

    let configuredPmTiles = [];
    let activePmTileLayerIds = [];
    let activePmTileSourceIds = [];
    let selectedBaseLayer = 'osm';
    let pmTilesApplySeq = 0;

    function clearPmTilesLayers() {
        if (!map) return;
        activePmTileLayerIds.forEach(id => {
            if (map.getLayer(id)) {
                try { map.removeLayer(id); } catch (e) { }
            }
        });
        activePmTileLayerIds = [];

        activePmTileSourceIds.forEach(sid => {
            if (map.getSource(sid)) {
                try { map.removeSource(sid); } catch (e) { }
            }
        });
        activePmTileSourceIds = [];

        for (let i = 0; i < 30; i++) {
            const sid = `pmtiles-source-${i}`;
            if (map.getSource(sid)) {
                try { map.removeSource(sid); } catch (e) { }
            }
        }

        if (map && typeof map.getTerrain === 'function' && map.getTerrain()) {
            try { map.setTerrain(null); } catch (e) { }
        }
        if (map && typeof map.setSky === 'function') {
            try { map.setSky(null); } catch (e) { }
        }
        activeTerrainSourceId = null;
    }

    window.pointedMap.setPmTilesLayers = async function (config) {
        const mySeq = ++pmTilesApplySeq;

        if (window.pointedMap && window.pointedMap.isPmTilesSupported === false) {
            clearPmTilesLayers();
            return;
        }

        let layers = [];
        let styleJson = null;
        let styleFileName = null;
        let styleUrl = null;
        let tileServerBase = 'http://127.0.0.1:18234/';

        if (!config && window._lastPointedMapPmTilesConfig) {
            config = window._lastPointedMapPmTilesConfig;
        } else if (!config && window._lastPmTilesConfig) {
            config = window._lastPmTilesConfig;
        }

        if (Array.isArray(config)) {
            layers = config;
        } else if (config && typeof config === 'object') {
            layers = config.layers || [];
            styleJson = config.styleJson || null;
            styleFileName = config.styleFileName || null;
            styleUrl = config.styleUrl || null;
            tileServerBase = config.tileServerBase || tileServerBase;
        }

        configuredPmTiles = layers;
        pendingPmTilesConfig = config;
        if (!map || !isLoaded) {
            console.info("[PointedMap] setPmTilesLayers saved as pending (map not loaded yet)");
            return;
        }

        // Preserve explicit UI Order (0 = top of list = foreground/topmost, higher order = bottom/background)
        const enabledLayers = configuredPmTiles
            .filter(l => l.isEnabled !== false)
            .map((l, idx) => ({ l, sortOrder: l.order != null ? l.order : idx }))
            .sort((a, b) => a.sortOrder - b.sortOrder)
            .map(entry => entry.l);

        if (enabledLayers.length === 0) {
            clearPmTilesLayers();
            return;
        }

        const layerOrderMap = new Map();
        enabledLayers.forEach((l, idx) => layerOrderMap.set(l.fileName, idx));

        // Try to parse style JSON if a style file was selected or styleJson provided
        let styleObj = null;
        if (styleFileName || styleJson) {
            if (styleJson && typeof styleJson === 'string' && styleJson.trim().length > 0) {
                try {
                    styleObj = JSON.parse(styleJson);
                } catch (e) {
                    console.warn("[PointedMap] Failed to parse styleJson string:", e);
                }
            }
            if (!styleObj && styleUrl) {
                try {
                    const resp = await fetch(styleUrl);
                    if (mySeq !== pmTilesApplySeq) return;
                    if (resp.ok) {
                        const text = await resp.text();
                        if (mySeq !== pmTilesApplySeq) return;
                        if (text && text.trim().length > 0) {
                            styleObj = JSON.parse(text);
                        }
                    }
                } catch (e) {
                    console.warn("[PointedMap] Failed to fetch or parse styleUrl:", e);
                }
            }
        }

        if (mySeq !== pmTilesApplySeq || !map || !isLoaded) return;

        // Pre-inspect PMTiles headers so vector style sources never hijack raster archives (e.g. FSTopo/historic maps)
        const layerMetaByFile = new Map();
        if (window.pmtiles) {
            await Promise.all(enabledLayers.map(async (l) => {
                try {
                    const p = new window.pmtiles.PMTiles(l.url);
                    const header = await p.getHeader();
                    let meta = null;
                    if (header && header.tileType === 1) {
                        try { meta = await p.getMetadata(); } catch (e) { }
                    }
                    layerMetaByFile.set(l.fileName, {
                        isVector: !!(header && header.tileType === 1),
                        header,
                        meta
                    });
                } catch (e) {
                    layerMetaByFile.set(l.fileName, { isVector: false, header: null, meta: null });
                }
            }));
        }

        if (mySeq !== pmTilesApplySeq || !map || !isLoaded) return;

        const isVectorFile = (l) => !layerMetaByFile.has(l.fileName) || layerMetaByFile.get(l.fileName).isVector;
        const isRasterFile = (l) => !layerMetaByFile.has(l.fileName) || !layerMetaByFile.get(l.fileName).isVector;
        const matchesSourceType = (sType, l) => (sType === 'vector') ? isVectorFile(l) : isRasterFile(l);

        // Track PMTile files consumed by style sources and collect sources/layers before mutating the map
        const consumedFileNames = new Set();
        const preparedSources = [];
        const preparedLayers = [];
        let preparedTerrainSourceId = null;
        let styleTerrainDef = null;

        if (styleObj && styleObj.layers && styleObj.layers.length > 0) {
            console.info("[PointedMap] Applying custom PMTiles style file:", styleFileName || "topo_style.json");

            // Track matched PMTiles files and discovered vector layers for each source ID
            const sourceMatchedLayer = {};
            const sourceVectorLayers = {};

            // Process sources defined in styleObj
            const sources = styleObj.sources || {};
            for (const [sId, srcDef] of Object.entries(sources)) {
                try {
                    const sCopy = JSON.parse(JSON.stringify(srcDef));
                    let resolvedUrl = null;
                    let matchedLayer = null;

                    // 1. Direct match with an enabled PMTiles layer (respecting vector vs raster tileType)
                    for (const l of enabledLayers) {
                        if (!matchesSourceType(sCopy.type, l)) continue;
                        const lName = l.fileName.toLowerCase();
                        const lStem = lName.replace(/\.pmtiles$/i, '');
                        if (sCopy.url && typeof sCopy.url === 'string') {
                            if (sCopy.url.toLowerCase().includes(lName) || sCopy.url.toLowerCase().includes(lStem)) {
                                resolvedUrl = `pmtiles://${l.url}`;
                                matchedLayer = l;
                                consumedFileNames.add(l.fileName);
                                break;
                            }
                        }
                        if (sId.toLowerCase() === lStem || sId.toLowerCase().includes(lStem) || lStem.includes(sId.toLowerCase())) {
                            resolvedUrl = `pmtiles://${l.url}`;
                            matchedLayer = l;
                            consumedFileNames.add(l.fileName);
                            break;
                        }
                    }

                    // 2. Semantic role matching (universal style resolution across states)
                    if (!resolvedUrl) {
                        const sIdLower = sId.toLowerCase();
                        const sUrlLower = (sCopy.url || '').toLowerCase();
                        const isDemRole = sCopy.type === 'raster-dem' || sIdLower.includes('terrain') || sIdLower.includes('dem') || sIdLower.includes('rgb') || sUrlLower.includes('terrain') || sUrlLower.includes('dem') || sUrlLower.includes('rgb');
                        const isHillshadeRole = sIdLower.includes('hillshade') || sIdLower.includes('shade') || sUrlLower.includes('hillshade') || sUrlLower.includes('shade');
                        const isRasterRole = sCopy.type === 'raster' && !isHillshadeRole;
                        const isContourRole = (sCopy.type === 'vector' && (sIdLower.includes('contour') || sIdLower.includes('elevation') || sUrlLower.includes('contour') || sUrlLower.includes('elevation')));
                        const isBaseRole = (sCopy.type === 'vector' && !isContourRole);

                        if (isDemRole) {
                            matchedLayer = enabledLayers.find(l => isRasterFile(l) && !consumedFileNames.has(l.fileName) && (l.fileName.toLowerCase().includes('terrain') || l.fileName.toLowerCase().includes('dem') || l.fileName.toLowerCase().includes('rgb'))) ||
                                enabledLayers.find(l => isRasterFile(l) && (l.fileName.toLowerCase().includes('terrain') || l.fileName.toLowerCase().includes('dem') || l.fileName.toLowerCase().includes('rgb')));
                        } else if (isHillshadeRole) {
                            matchedLayer = enabledLayers.find(l => isRasterFile(l) && !consumedFileNames.has(l.fileName) && (l.fileName.toLowerCase().includes('hillshade') || l.fileName.toLowerCase().includes('shade'))) ||
                                enabledLayers.find(l => isRasterFile(l) && (l.fileName.toLowerCase().includes('hillshade') || l.fileName.toLowerCase().includes('shade')));
                        } else if (isRasterRole) {
                            matchedLayer = enabledLayers.find(l => isRasterFile(l) && !consumedFileNames.has(l.fileName) && l.fileName.toLowerCase().includes('raster'));
                        } else if (isContourRole) {
                            matchedLayer = enabledLayers.find(l => isVectorFile(l) && !consumedFileNames.has(l.fileName) && l.fileName.toLowerCase().includes('contour')) ||
                                enabledLayers.find(l => isVectorFile(l) && l.fileName.toLowerCase().includes('contour'));
                        } else if (isBaseRole) {
                            matchedLayer = enabledLayers.find(l => isVectorFile(l) && !consumedFileNames.has(l.fileName) && (l.fileName.toLowerCase().includes('base') || l.fileName.toLowerCase().includes('osm') || l.fileName.toLowerCase().includes('map')) && !l.fileName.toLowerCase().includes('contour') && !l.fileName.toLowerCase().includes('hillshade')) ||
                                enabledLayers.find(l => isVectorFile(l) && !consumedFileNames.has(l.fileName) && !l.fileName.toLowerCase().includes('contour') && !l.fileName.toLowerCase().includes('hillshade') && !l.fileName.toLowerCase().includes('raster') && !l.fileName.toLowerCase().includes('terrain') && !l.fileName.toLowerCase().includes('dem')) ||
                                enabledLayers.find(l => isVectorFile(l) && !l.fileName.toLowerCase().includes('contour') && !l.fileName.toLowerCase().includes('hillshade') && !l.fileName.toLowerCase().includes('raster'));
                        }

                        if (matchedLayer) {
                            resolvedUrl = `pmtiles://${matchedLayer.url}`;
                            consumedFileNames.add(matchedLayer.fileName);
                        }
                    }

                    // 3. Fallback by raw type if still unresolved (do not hijack unrelated vector/historic rasters)
                    if (!resolvedUrl) {
                        if (sCopy.type === 'vector') {
                            const vec = enabledLayers.find(l => isVectorFile(l) && !consumedFileNames.has(l.fileName) && !l.fileName.toLowerCase().includes('hillshade') && !l.fileName.toLowerCase().includes('raster')) ||
                                enabledLayers.find(l => isVectorFile(l) && !l.fileName.toLowerCase().includes('hillshade') && !l.fileName.toLowerCase().includes('raster'));
                            if (vec) {
                                resolvedUrl = `pmtiles://${vec.url}`;
                                matchedLayer = vec;
                                consumedFileNames.add(vec.fileName);
                            }
                        } else if (sCopy.type === 'raster') {
                            const sIdLower = sId.toLowerCase();
                            const isHillshadeSource = sIdLower.includes('hillshade') || sIdLower.includes('shade');
                            const ras = isHillshadeSource
                                ? enabledLayers.find(l => isRasterFile(l) && !consumedFileNames.has(l.fileName) && (l.fileName.toLowerCase().includes('hillshade') || l.fileName.toLowerCase().includes('shade')))
                                : enabledLayers.find(l => isRasterFile(l) && !consumedFileNames.has(l.fileName) && (l.fileName.toLowerCase().includes('hillshade') || l.fileName.toLowerCase().includes('raster')));
                            if (ras) {
                                resolvedUrl = `pmtiles://${ras.url}`;
                                matchedLayer = ras;
                                consumedFileNames.add(ras.fileName);
                            }
                        } else if (sCopy.type === 'raster-dem') {
                            const dem = enabledLayers.find(l => isRasterFile(l) && !consumedFileNames.has(l.fileName) && (l.fileName.toLowerCase().includes('terrain') || l.fileName.toLowerCase().includes('dem') || l.fileName.toLowerCase().includes('rgb'))) ||
                                enabledLayers.find(l => isRasterFile(l) && (l.fileName.toLowerCase().includes('terrain') || l.fileName.toLowerCase().includes('dem') || l.fileName.toLowerCase().includes('rgb')));
                            if (dem) {
                                resolvedUrl = `pmtiles://${dem.url}`;
                                matchedLayer = dem;
                                consumedFileNames.add(dem.fileName);
                            }
                        }
                    }

                    if (matchedLayer) {
                        sourceMatchedLayer[sId] = matchedLayer;
                    }

                    if (resolvedUrl) {
                        sCopy.url = resolvedUrl;
                        delete sCopy.tiles;
                    } else if (sCopy.url) {
                        let cleanUrl = sCopy.url.replace(/^pmtiles:\/\//i, '');
                        if (!cleanUrl.startsWith('http://') && !cleanUrl.startsWith('https://')) {
                            sCopy.url = `pmtiles://${tileServerBase}pmtiles/${cleanUrl}`;
                        } else {
                            sCopy.url = `pmtiles://${cleanUrl}`;
                        }
                        delete sCopy.tiles;
                    }

                    if (sCopy.type === 'raster' && !sCopy.tileSize) {
                        sCopy.tileSize = 256;
                    }

                    if (sCopy.type === 'raster-dem') {
                        if (!sCopy.tileSize) sCopy.tileSize = 256;
                        if (!sCopy.encoding) sCopy.encoding = 'mapbox';
                        preparedTerrainSourceId = sId;
                    }

                    if (sCopy.type === 'vector' && matchedLayer && layerMetaByFile.has(matchedLayer.fileName)) {
                        try {
                            const meta = layerMetaByFile.get(matchedLayer.fileName).meta;
                            let vl = meta && (meta.vector_layers || (meta.tilestats && meta.tilestats.layers));
                            if (typeof vl === 'string') {
                                try { vl = JSON.parse(vl); } catch (e) { }
                            }
                            if (Array.isArray(vl) && vl.length > 0) {
                                sourceVectorLayers[sId] = vl.map(v => (typeof v === 'string') ? v : (v.id || v.layer || v.name)).filter(Boolean);
                            }
                        } catch (metaErr) { }
                    }

                    preparedSources.push({ id: sId, def: sCopy });
                } catch (srcErr) {
                    console.warn("[PointedMap] Error preparing style source:", sId, srcErr);
                }
            }

            const preparedSourceIds = new Set(preparedSources.map(s => s.id));
            const validMapLibreLayerTypes = ['fill', 'line', 'symbol', 'circle', 'heatmap', 'fill-extrusion', 'raster', 'hillshade', 'background'];

            // Collect style layers with their UI stack order before adding to map
            for (const lDef of styleObj.layers) {
                if (!lDef || !lDef.id) continue;
                try {
                    const lCopy = JSON.parse(JSON.stringify(lDef));
                    lCopy.layout = lCopy.layout || {};
                    lCopy.layout.visibility = (selectedBaseLayer === 'pmtiles') ? 'visible' : 'none';

                    // Collect 'sky' layers to apply via map.setSky during commit
                    if (lCopy.type === 'sky') {
                        preparedLayers.push({ id: lCopy.id, isSky: true, def: lCopy, order: Number.MAX_SAFE_INTEGER, subIndex: preparedLayers.length });
                        continue;
                    }

                    // Skip any layer types unsupported by MapLibre (e.g. Mapbox custom types like 'model', 'slot', etc.)
                    if (!validMapLibreLayerTypes.includes(lCopy.type)) {
                        console.warn("[PointedMap] Skipping unsupported layer type:", lCopy.id, lCopy.type);
                        continue;
                    }

                    // All MapLibre layers except 'background' require a prepared source
                    if (lCopy.type !== 'background') {
                        if (!lCopy.source || !preparedSourceIds.has(lCopy.source)) {
                            continue;
                        }
                    }

                    // Remove unsupported paint properties that cause MapLibre validator errors
                    if (lCopy.paint && lCopy.paint['raster-blend-mode']) {
                        delete lCopy.paint['raster-blend-mode'];
                    }

                    // Automatically reconcile vector source-layer if needed (e.g. "az_contours" vs "contours" vs "ut_contours")
                    if (lCopy['source-layer'] && lCopy.source && sourceVectorLayers[lCopy.source]) {
                        const availableVectorLayers = sourceVectorLayers[lCopy.source];
                        if (availableVectorLayers.length > 0 && !availableVectorLayers.includes(lCopy['source-layer'])) {
                            if (availableVectorLayers.length === 1) {
                                lCopy['source-layer'] = availableVectorLayers[0];
                            } else {
                                const matchingVl = availableVectorLayers.find(v => v.toLowerCase() === lCopy['source-layer'].toLowerCase()) ||
                                    availableVectorLayers.find(v => v.toLowerCase().includes('contour') && lCopy['source-layer'].toLowerCase().includes('contour')) ||
                                    availableVectorLayers.find(v => (lCopy['source-layer'] === 'roads' || lCopy['source-layer'].includes('road')) && (v.toLowerCase() === 'transportation_name' || v.toLowerCase() === 'transportation' || v.toLowerCase().includes('road')));
                                if (matchingVl) {
                                    lCopy['source-layer'] = matchingVl;
                                }
                            }
                        }
                    }

                    // Auto-fix empty operator in filter if present
                    if (Array.isArray(lCopy.filter) && lCopy.filter[0] === '') {
                        lCopy.filter[0] = '==';
                    }

                    let layerOrder = enabledLayers.length;
                    if (lCopy.type === 'background') {
                        layerOrder = Number.MAX_SAFE_INTEGER;
                    } else if (lCopy.source && sourceMatchedLayer[lCopy.source] && layerOrderMap.has(sourceMatchedLayer[lCopy.source].fileName)) {
                        layerOrder = layerOrderMap.get(sourceMatchedLayer[lCopy.source].fileName);
                    }

                    const needsGlyphs = !!(lCopy.layout && lCopy.layout['text-field']);
                    preparedLayers.push({
                        id: lCopy.id,
                        def: lCopy,
                        order: layerOrder,
                        subIndex: preparedLayers.length,
                        glyphUrl: needsGlyphs ? ((styleObj && styleObj.glyphs) || "https://demotiles.maplibre.org/font/{fontstack}/{range}.pbf") : null
                    });
                } catch (lErr) {
                    console.warn("[PointedMap] Error preparing style layer:", lDef.id, lErr);
                }
            }

            if (styleObj.terrain && styleObj.terrain.source && preparedSourceIds.has(styleObj.terrain.source)) {
                styleTerrainDef = {
                    source: styleObj.terrain.source,
                    exaggeration: styleObj.terrain.exaggeration != null ? styleObj.terrain.exaggeration : 1.25
                };
            }
        }

        // Collect any remaining enabled PMTiles layers that weren't consumed by the style
        // (or all of them if no style file was selected or style had no layers)
        const unconsumedLayers = enabledLayers.filter(l => !consumedFileNames.has(l.fileName));

        for (let i = 0; i < unconsumedLayers.length; i++) {
            const l = unconsumedLayers[i];
            const sourceId = `pmtiles-source-${i}`;
            const layerId = `pmtiles-layer-${i}`;
            const layerOrder = layerOrderMap.has(l.fileName) ? layerOrderMap.get(l.fileName) : (enabledLayers.length + i);

            try {
                const info = layerMetaByFile.get(l.fileName);
                const header = info && info.header ? info.header : await new window.pmtiles.PMTiles(l.url).getHeader();
                if (mySeq !== pmTilesApplySeq) return;
                const isVector = (header.tileType === 1);

                if (isVector) {
                    preparedSources.push({
                        id: sourceId,
                        def: {
                            type: 'vector',
                            url: `pmtiles://${l.url}`
                        }
                    });

                    let meta = info ? info.meta : null;
                    if (!meta) {
                        try { meta = await new window.pmtiles.PMTiles(l.url).getMetadata(); } catch (e) { }
                        if (mySeq !== pmTilesApplySeq) return;
                    }

                    let vectorLayerNames = [];
                    if (meta) {
                        let rawVl = meta.vector_layers;
                        if (typeof rawVl === 'string') {
                            try { rawVl = JSON.parse(rawVl); } catch (e) { }
                        }
                        if (!rawVl && meta.json) {
                            try {
                                const parsedJson = (typeof meta.json === 'string') ? JSON.parse(meta.json) : meta.json;
                                rawVl = parsedJson.vector_layers || parsedJson.layers;
                            } catch (e) { }
                        }
                        if (!rawVl && meta.tilestats && meta.tilestats.layers) {
                            rawVl = meta.tilestats.layers;
                        }

                        if (Array.isArray(rawVl) && rawVl.length > 0) {
                            rawVl.forEach(v => {
                                const id = (typeof v === 'string') ? v : (v.id || v.layer || v.name);
                                if (id && !vectorLayerNames.includes(id)) {
                                    vectorLayerNames.push(id);
                                }
                            });
                        }
                    }

                    // Fallback to name/stem if vector_layers was not found in metadata
                    if (vectorLayerNames.length === 0) {
                        const stem = (l.fileName || '').replace(/\.pmtiles$/i, '');
                        const candidates = [];
                        if (meta && meta.name) candidates.push(meta.name);
                        if (stem) candidates.push(stem);
                        if (stem.includes('contour')) candidates.push('az_contours', 'contours', 'contour');
                        candidates.forEach(c => {
                            if (c && !vectorLayerNames.includes(c)) vectorLayerNames.push(c);
                        });
                        if (vectorLayerNames.length === 0) {
                            vectorLayerNames.push('default');
                        }
                    }

                    vectorLayerNames.forEach((layerName, idx) => {
                        const vlId = `${layerId}-${layerName}-${idx}`;
                        preparedLayers.push({
                            id: vlId,
                            order: layerOrder,
                            subIndex: preparedLayers.length,
                            def: {
                                id: vlId,
                                source: sourceId,
                                'source-layer': layerName,
                                type: 'line',
                                paint: {
                                    'line-color': '#475569',
                                    'line-width': 1.5,
                                    'line-opacity': l.opacity != null ? l.opacity : 1.0
                                },
                                layout: {
                                    visibility: selectedBaseLayer === 'pmtiles' ? 'visible' : 'none'
                                }
                            }
                        });

                        const isRoadLayer = layerName === 'roads' || layerName === 'transportation_name' || layerName === 'transportation' || layerName.toLowerCase().includes('road');
                        if (isRoadLayer) {
                            const symId = `${vlId}-names`;
                            preparedLayers.push({
                                id: symId,
                                order: layerOrder,
                                subIndex: preparedLayers.length,
                                glyphUrl: (styleObj && styleObj.glyphs) || "https://demotiles.maplibre.org/font/{fontstack}/{range}.pbf",
                                def: {
                                    id: symId,
                                    source: sourceId,
                                    'source-layer': layerName,
                                    type: 'symbol',
                                    minzoom: 11,
                                    layout: {
                                        'symbol-placement': 'line',
                                        'symbol-spacing': 250,
                                        'text-field': ['coalesce', ['get', 'name'], ['get', 'name:en'], ['get', 'ref'], ''],
                                        'text-font': ['Noto Sans Regular'],
                                        'text-size': ['interpolate', ['linear'], ['zoom'], 11, 9.5, 14, 11, 16, 12.5],
                                        visibility: selectedBaseLayer === 'pmtiles' ? 'visible' : 'none'
                                    },
                                    paint: {
                                        'text-color': '#1e293b',
                                        'text-halo-color': 'rgba(255, 255, 255, 0.95)',
                                        'text-halo-width': 2.0
                                    }
                                }
                            });
                        }
                    });
                } else {
                    const fileNameLower = (l.fileName || '').toLowerCase();
                    const isDem = fileNameLower.includes('terrain') || fileNameLower.includes('dem') || fileNameLower.includes('elevation') || fileNameLower.includes('rgb');
                    if (isDem) {
                        preparedSources.push({
                            id: sourceId,
                            def: {
                                type: 'raster-dem',
                                url: `pmtiles://${l.url}`,
                                tileSize: 256,
                                encoding: 'mapbox'
                            }
                        });
                        if (!preparedTerrainSourceId) {
                            preparedTerrainSourceId = sourceId;
                        }
                    } else {
                        preparedSources.push({
                            id: sourceId,
                            def: {
                                type: 'raster',
                                url: `pmtiles://${l.url}`,
                                tileSize: 256
                            }
                        });

                        preparedLayers.push({
                            id: layerId,
                            order: layerOrder,
                            subIndex: preparedLayers.length,
                            def: {
                                id: layerId,
                                source: sourceId,
                                type: 'raster',
                                paint: {
                                    'raster-opacity': l.opacity != null ? l.opacity : 1.0
                                },
                                layout: {
                                    visibility: selectedBaseLayer === 'pmtiles' ? 'visible' : 'none'
                                }
                            }
                        });
                    }
                }
            } catch (err) {
                console.warn(`[PointedMap] Skipping PMTiles layer "${l.fileName}":`, err.message || err);
            }
        }

        // Final staleness check right before mutating MapLibre state synchronously
        if (mySeq !== pmTilesApplySeq || !map || !isLoaded) return;

        clearPmTilesLayers();

        // Anchor layer beneath which PMTiles are rendered (so UI overlays and PAD-US public lands overlay stay on top)
        const anchorLayer = map.getLayer('padus-layer')
            ? 'padus-layer'
            : (map.getLayer('fov-fill-layer') ? 'fov-fill-layer' : undefined);

        if (styleObj && styleObj.layers && styleObj.layers.length > 0) {
            if (styleObj.glyphs && map.style) {
                try {
                    map.style.glyphs = styleObj.glyphs;
                    if (map.style.stylesheet) map.style.stylesheet.glyphs = styleObj.glyphs;
                    if (map.style.glyphManager && typeof map.style.glyphManager.setURL === 'function') {
                        map.style.glyphManager.setURL(styleObj.glyphs);
                    }
                } catch (e) { }
            }
            if (styleObj.sprite && map.style) {
                try {
                    map.style.sprite = styleObj.sprite;
                    if (map.style.stylesheet) map.style.stylesheet.sprite = styleObj.sprite;
                } catch (e) { }
            }
            registerCustomMapIcons(map);

            if (styleObj.sky && typeof map.setSky === 'function') {
                try {
                    map.setSky(styleObj.sky);
                } catch (skyErr) {
                    console.warn("[PointedMap] Error applying root sky property:", skyErr);
                }
            }
        }

        // Add all prepared sources
        for (const s of preparedSources) {
            try {
                if (!map.getSource(s.id)) {
                    map.addSource(s.id, s.def);
                    activePmTileSourceIds.push(s.id);
                }
            } catch (srcErr) {
                console.warn("[PointedMap] Error adding PMTiles source:", s.id, srcErr);
            }
        }

        // Sort bottom-to-top so higher UI Order adds first (underneath), and lower UI Order (0 = top) adds last (on top) before anchorLayer
        preparedLayers.sort((a, b) => {
            if (b.order !== a.order) return b.order - a.order;
            return a.subIndex - b.subIndex;
        });

        for (const item of preparedLayers) {
            if (item.isSky) {
                if (typeof map.setSky === 'function') {
                    try {
                        map.setSky(item.def.paint || {});
                    } catch (skyErr) {
                        console.warn("[PointedMap] Error applying sky layer paint via setSky:", skyErr);
                    }
                }
                continue;
            }
            try {
                if (item.glyphUrl && map.style) {
                    if (!map.style.stylesheet) map.style.stylesheet = {};
                    if (!map.style.stylesheet.glyphs) map.style.stylesheet.glyphs = item.glyphUrl;
                    if (!map.style.glyphs) map.style.glyphs = item.glyphUrl;
                    if (map.style.glyphManager && typeof map.style.glyphManager.setURL === 'function') {
                        map.style.glyphManager.setURL(item.glyphUrl);
                    }
                }
                if (map.getLayer(item.id)) {
                    map.removeLayer(item.id);
                }
                map.addLayer(item.def, anchorLayer);
                activePmTileLayerIds.push(item.id);
            } catch (lErr) {
                console.warn("[PointedMap] Error adding PMTiles layer:", item.id, lErr);
            }
        }

        // Apply 3D terrain if defined/detected
        if (styleTerrainDef && map.getSource(styleTerrainDef.source)) {
            activeTerrainSourceId = styleTerrainDef.source;
            if (map.getPitch() > 20) {
                try {
                    map.setTerrain(styleTerrainDef);
                    console.info("[PointedMap] 3D Terrain enabled from style:", styleTerrainDef.source);
                } catch (tErr) {
                    console.warn("[PointedMap] Error applying style terrain:", tErr);
                }
            }
        } else if (preparedTerrainSourceId && map.getSource(preparedTerrainSourceId)) {
            activeTerrainSourceId = preparedTerrainSourceId;
            if (map.getPitch() > 20) {
                try {
                    map.setTerrain({ source: preparedTerrainSourceId, exaggeration: 1.25 });
                    console.info("[PointedMap] 3D Terrain enabled from source:", preparedTerrainSourceId);
                } catch (tErr) {
                    console.warn("[PointedMap] Error applying terrain source:", tErr);
                }
            }
        }

        ensurePadUsLayerPosition();
        if (map.getLayer('padus-layer')) {
            map.setLayoutProperty('padus-layer', 'visibility', isPadUsVisible ? 'visible' : 'none');
            map.setPaintProperty('padus-layer', 'raster-opacity', 0.35);
        }
    };

    let isPadUsVisible = false;

    function ensurePadUsLayerPosition() {
        if (!map || !map.getLayer('padus-layer')) return;
        const anchor = map.getLayer('fov-fill-layer') ? 'fov-fill-layer' : undefined;
        try {
            if (anchor && map.getLayer(anchor)) {
                map.moveLayer('padus-layer', anchor);
            } else {
                map.moveLayer('padus-layer');
            }
        } catch (e) {
            console.warn("[PointedMap] Error positioning padus-layer:", e);
        }
    }

    window.pointedMap.setPadUsVisible = function (visible) {
        isPadUsVisible = !!visible;
        if (map && map.getLayer('padus-layer')) {
            map.setLayoutProperty('padus-layer', 'visibility', isPadUsVisible ? 'visible' : 'none');
            map.setPaintProperty('padus-layer', 'raster-opacity', 0.35);
            if (isPadUsVisible) {
                ensurePadUsLayerPosition();
            }
        }
    };

    async function setBaseLayer(layerKey) {
        if (!map || !isLoaded) {
            selectedBaseLayer = layerKey;
            return;
        }
        if (layerKey === 'streets') layerKey = 'osm';
        if (layerKey === 'pmtiles' && window.pointedMap && window.pointedMap.isPmTilesSupported === false) {
            layerKey = 'osm';
        }
        selectedBaseLayer = layerKey;

        const baseRasterLayers = [
            'osm-layer',
            'topo-layer',
            'satellite-layer',
            'quads-layer',
            'opentopo-layer',
            'hybrid-reference-layer'
        ];
        baseRasterLayers.forEach(id => {
            if (map.getLayer(id)) {
                map.setLayoutProperty(id, 'visibility', 'none');
            }
        });

        if (layerKey === 'pmtiles') {
            const cfg = pendingPmTilesConfig || window._lastPointedMapPmTilesConfig || window._lastPmTilesConfig;
            if (activePmTileLayerIds.length === 0 && cfg) {
                try {
                    await window.pointedMap.setPmTilesLayers(cfg);
                } catch (e) {
                    console.warn("[PointedMap] Error loading pending PMTiles in setBaseLayer:", e);
                }
            }
            activePmTileLayerIds.forEach(id => {
                if (map.getLayer(id)) {
                    map.setLayoutProperty(id, 'visibility', 'visible');
                }
            });
            ensurePadUsLayerPosition();
            if (map.getLayer('padus-layer')) {
                map.setLayoutProperty('padus-layer', 'visibility', isPadUsVisible ? 'visible' : 'none');
            }

            // If 3D pitch is active, ensure terrain is applied
            if (map.getPitch() > 20 && activeTerrainSourceId && map.getSource(activeTerrainSourceId)) {
                try {
                    map.setTerrain({ source: activeTerrainSourceId, exaggeration: 1.25 });
                } catch (e) { }
            }
            return;
        }

        // Hide PMTiles
        activePmTileLayerIds.forEach(id => {
            if (map.getLayer(id)) {
                map.setLayoutProperty(id, 'visibility', 'none');
            }
        });

        if (layerKey === 'osm') {
            if (map.getLayer('osm-layer')) map.setLayoutProperty('osm-layer', 'visibility', 'visible');
        } else if (layerKey === 'topo') {
            if (map.getLayer('topo-layer')) map.setLayoutProperty('topo-layer', 'visibility', 'visible');
        } else if (layerKey === 'satellite') {
            if (map.getLayer('satellite-layer')) map.setLayoutProperty('satellite-layer', 'visibility', 'visible');
        } else if (layerKey === 'quads') {
            if (map.getLayer('quads-layer')) map.setLayoutProperty('quads-layer', 'visibility', 'visible');
        } else if (layerKey === 'opentopo') {
            if (map.getLayer('opentopo-layer')) map.setLayoutProperty('opentopo-layer', 'visibility', 'visible');
        } else if (layerKey === 'hybrid') {
            if (map.getLayer('satellite-layer')) map.setLayoutProperty('satellite-layer', 'visibility', 'visible');
            if (map.getLayer('hybrid-reference-layer')) map.setLayoutProperty('hybrid-reference-layer', 'visibility', 'visible');
        }
    }

    window.pointedMap.setBaseLayer = setBaseLayer;

    // Custom Layer Switcher Control for MapLibre
    class LayerSwitcherControl {
        onAdd(mapInstance) {
            this._map = mapInstance;
            this._container = document.createElement('div');
            this._container.className = 'maplibregl-ctrl maplibregl-ctrl-group pointed-layer-ctrl';
            this._container.style.position = 'relative';
            this._container.style.backgroundColor = '#FFFFFF';
            this._container.style.borderRadius = '6px';
            this._container.style.boxShadow = '0 2px 6px rgba(0,0,0,0.25)';
            this._container.style.fontFamily = 'Inter, -apple-system, sans-serif';
            this._container.style.fontSize = '12px';
            this._container.style.color = '#1E293B';

            const btn = document.createElement('button');
            btn.type = 'button';
            btn.title = 'Switch Map Layer';
            btn.style.width = '32px';
            btn.style.height = '32px';
            btn.style.border = 'none';
            btn.style.background = 'transparent';
            btn.style.cursor = 'pointer';
            btn.style.display = 'flex';
            btn.style.alignItems = 'center';
            btn.style.justifyContent = 'center';
            btn.innerHTML = `
                <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="#1E293B" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
                    <polygon points="12 2 2 7 12 12 22 7 12 2"></polygon>
                    <polyline points="2 17 12 22 22 17"></polyline>
                    <polyline points="2 12 12 17 22 12"></polyline>
                </svg>`;

            const panel = document.createElement('div');
            panel.className = 'pointed-layer-panel';
            panel.style.display = 'none';
            panel.style.position = 'absolute';
            panel.style.top = '0';
            panel.style.right = '36px';
            panel.style.backgroundColor = '#FFFFFF';
            panel.style.borderRadius = '6px';
            panel.style.boxShadow = '0 4px 12px rgba(0,0,0,0.2)';
            panel.style.padding = '8px 12px';
            panel.style.minWidth = '175px';
            panel.style.whiteSpace = 'nowrap';
            panel.style.zIndex = '1000';

            const stopProp = (e) => e.stopPropagation();
            panel.addEventListener('mousedown', stopProp);
            panel.addEventListener('touchstart', stopProp);
            panel.addEventListener('click', stopProp);

            const isPmTilesSupported = (window.pointedMap && window.pointedMap.isPmTilesSupported !== false);

            const layerOptions = [
                { key: 'osm', label: 'OpenStreetMap' },
                { key: 'topo', label: 'Topographic (Esri)' },
                { key: 'satellite', label: 'Satellite (Esri)' },
                { key: 'quads', label: 'USGS Quads' },
                { key: 'opentopo', label: 'OpenTopoMap' },
                { key: 'hybrid', label: 'Satellite Hybrid' }
            ];

            if (isPmTilesSupported) {
                layerOptions.push({ key: 'pmtiles', label: 'PMTiles (Offline)' });
            }

            layerOptions.forEach(item => {
                const label = document.createElement('label');
                label.style.display = 'flex';
                label.style.alignItems = 'center';
                label.style.cursor = 'pointer';
                label.style.margin = '4px 0';

                const radio = document.createElement('input');
                radio.type = 'radio';
                radio.name = 'pointed-base-layer';
                radio.value = item.key;
                radio.checked = item.key === selectedBaseLayer;
                radio.style.marginRight = '8px';

                radio.addEventListener('change', () => {
                    if (radio.checked) {
                        selectedBaseLayer = item.key;
                        setBaseLayer(selectedBaseLayer);
                        if (item.key === 'pmtiles' && (!configuredPmTiles || configuredPmTiles.length === 0 || !configuredPmTiles.some(x => x.isEnabled))) {
                            if (window.pointedMap.onConfigurePmTilesRequested) {
                                window.pointedMap.onConfigurePmTilesRequested();
                            }
                        }
                    }
                });

                label.appendChild(radio);
                label.appendChild(document.createTextNode(item.label));
                panel.appendChild(label);
            });

            if (isPmTilesSupported) {
                // "Configure PMTiles..." button inside panel
                const configBtn = document.createElement('button');
                configBtn.type = 'button';
                configBtn.innerText = '⚙️ Configure PMTiles...';
                configBtn.style.display = 'block';
                configBtn.style.width = '100%';
                configBtn.style.marginTop = '8px';
                configBtn.style.padding = '5px 8px';
                configBtn.style.fontSize = '11px';
                configBtn.style.fontWeight = '600';
                configBtn.style.color = '#0284C7';
                configBtn.style.background = '#F0F9FF';
                configBtn.style.border = '1px solid #BAE6FD';
                configBtn.style.borderRadius = '5px';
                configBtn.style.cursor = 'pointer';
                configBtn.addEventListener('click', (e) => {
                    e.stopPropagation();
                    togglePanel(false);
                    if (window.pointedMap.onConfigurePmTilesRequested) {
                        window.pointedMap.onConfigurePmTilesRequested();
                    }
                });
                panel.appendChild(configBtn);
            }

            const togglePanel = (show) => {
                panel.style.display = show ? 'block' : 'none';
            };

            btn.addEventListener('click', (e) => {
                e.stopPropagation();
                togglePanel(panel.style.display === 'none');
            });

            this._container.addEventListener('mouseenter', () => togglePanel(true));
            this._container.addEventListener('mouseleave', () => togglePanel(false));

            this._container.appendChild(btn);
            this._container.appendChild(panel);
            return this._container;
        }

        onRemove() {
            if (this._container && this._container.parentNode) {
                this._container.parentNode.removeChild(this._container);
            }
            this._map = undefined;
        }
    }

    window.pointedMap.init = function (container, options, onLocationPicked, onDirectionChanged) {
        if (!container) return;

        registerPmtiles();

        onLocationPickedCb = onLocationPicked;
        onDirectionChangedCb = onDirectionChanged;

        if (options) {
            if (options.lat != null && options.lon != null) {
                const [cLat, cLon] = clampToConus(options.lat, options.lon);
                currentLat = cLat;
                currentLon = cLon;
            }
            if (options.bearing != null) currentBearing = options.bearing;
            if (options.fov != null) currentFov = options.fov;
        }

        container.innerHTML = '';
        container.style.position = 'relative';
        container.style.width = '100%';
        container.style.height = '100%';

        isLoaded = false;

        const mapStyle = {
            version: 8,
            glyphs: "https://demotiles.maplibre.org/font/{fontstack}/{range}.pbf",
            sources: {
                "osm-source": {
                    type: "raster",
                    tiles: [
                        "https://tile.openstreetmap.org/{z}/{x}/{y}.png"
                    ],
                    tileSize: 256,
                    attribution: "© OpenStreetMap contributors",
                    maxzoom: 19
                },
                "topo-source": {
                    type: "raster",
                    tiles: [
                        "https://server.arcgisonline.com/ArcGIS/rest/services/World_Topo_Map/MapServer/tile/{z}/{y}/{x}"
                    ],
                    tileSize: 256,
                    attribution: "Tiles © Esri",
                    maxzoom: 18
                },
                "satellite-source": {
                    type: "raster",
                    tiles: [
                        "https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}"
                    ],
                    tileSize: 256,
                    attribution: "Tiles © Esri",
                    maxzoom: 18
                },
                "quads-source": {
                    type: "raster",
                    tiles: [
                        "https://services.arcgisonline.com/ArcGIS/rest/services/USA_Topo_Maps/MapServer/tile/{z}/{y}/{x}"
                    ],
                    tileSize: 256,
                    attribution: "USGS / Esri",
                    maxzoom: 15
                },
                "opentopo-source": {
                    type: "raster",
                    tiles: [
                        "https://a.tile.opentopomap.org/{z}/{x}/{y}.png",
                        "https://b.tile.opentopomap.org/{z}/{x}/{y}.png",
                        "https://c.tile.opentopomap.org/{z}/{x}/{y}.png"
                    ],
                    tileSize: 256,
                    attribution: "© OpenTopoMap (CC-BY-SA)",
                    maxzoom: 17
                },
                "hybrid-reference-source": {
                    type: "raster",
                    tiles: [
                        "https://server.arcgisonline.com/ArcGIS/rest/services/Reference/World_Boundaries_and_Places/MapServer/tile/{z}/{y}/{x}"
                    ],
                    tileSize: 256,
                    attribution: "Esri Labels",
                    maxzoom: 18
                },
                "padus-source": {
                    type: "raster",
                    tiles: [
                        "https://gis.blm.gov/arcgis/rest/services/lands/BLM_Natl_SMA_Cached_without_PriUnk/MapServer/tile/{z}/{y}/{x}"
                    ],
                    tileSize: 256,
                    attribution: "BLM / USFS / NPS / State Lands",
                    maxzoom: 18
                },
                "fov-source": {
                    type: "geojson",
                    data: {
                        type: "Feature",
                        geometry: {
                            type: "Polygon",
                            coordinates: [[]]
                        }
                    }
                },
                "arrowhead-source": {
                    type: "geojson",
                    data: {
                        type: "Feature",
                        geometry: {
                            type: "Polygon",
                            coordinates: [[]]
                        }
                    }
                },
                "direction-line-source": {
                    type: "geojson",
                    data: {
                        type: "Feature",
                        geometry: {
                            type: "LineString",
                            coordinates: []
                        }
                    }
                },
                "farthest-line-source": {
                    type: "geojson",
                    data: {
                        type: "Feature",
                        geometry: {
                            type: "LineString",
                            coordinates: []
                        }
                    }
                }
            },
            layers: [
                {
                    id: "osm-layer",
                    type: "raster",
                    source: "osm-source",
                    layout: { visibility: "visible" }
                },
                {
                    id: "topo-layer",
                    type: "raster",
                    source: "topo-source",
                    layout: { visibility: "none" }
                },
                {
                    id: "satellite-layer",
                    type: "raster",
                    source: "satellite-source",
                    layout: { visibility: "none" }
                },
                {
                    id: "quads-layer",
                    type: "raster",
                    source: "quads-source",
                    layout: { visibility: "none" }
                },
                {
                    id: "opentopo-layer",
                    type: "raster",
                    source: "opentopo-source",
                    layout: { visibility: "none" }
                },
                {
                    id: "hybrid-reference-layer",
                    type: "raster",
                    source: "hybrid-reference-source",
                    layout: { visibility: "none" }
                },
                {
                    id: "padus-layer",
                    type: "raster",
                    source: "padus-source",
                    layout: { visibility: "none" },
                    paint: { "raster-opacity": 0.35 }
                },
                {
                    id: "fov-fill-layer",
                    type: "fill",
                    source: "fov-source",
                    paint: {
                        "fill-color": "#38BDF8",
                        "fill-opacity": 0.18
                    }
                },
                {
                    id: "fov-line-layer",
                    type: "line",
                    source: "fov-source",
                    paint: {
                        "line-color": "#38BDF8",
                        "line-width": 1.5,
                        "line-opacity": 0.7,
                        "line-dasharray": [2, 2]
                    }
                },
                {
                    id: "direction-line-layer",
                    type: "line",
                    source: "direction-line-source",
                    paint: {
                        "line-color": "#0284C7",
                        "line-width": 2.5,
                        "line-opacity": 0.45,
                        "line-dasharray": [3, 3]
                    }
                },
                {
                    id: "farthest-line-layer",
                    type: "line",
                    source: "farthest-line-source",
                    paint: {
                        "line-color": "#00BFFF",
                        "line-width": 3.5,
                        "line-opacity": 1.0
                    }
                },
                {
                    id: "arrowhead-fill-layer",
                    type: "fill",
                    source: "arrowhead-source",
                    paint: {
                        "fill-color": "#38BDF8",
                        "fill-opacity": 0.95
                    }
                },
                {
                    id: "arrowhead-line-layer",
                    type: "line",
                    source: "arrowhead-source",
                    paint: {
                        "line-color": "#0284C7",
                        "line-width": 1.5
                    }
                }
            ]
        };

        mapContainerElement = container;

        map = new window.maplibregl.Map({
            container: container,
            style: mapStyle,
            center: [currentLon, currentLat],
            zoom: 11,
            minZoom: 4,
            maxZoom: 18,
            maxPitch: 85,
            maxBounds: [[CONUS_WEST, CONUS_SOUTH], [CONUS_EAST, CONUS_NORTH]],
            pitchWithRotate: true,
            dragRotate: true,
            touchPitch: true
        });

        map.on('styleimagemissing', function (e) {
            registerSingleIcon(map, e.id);
        });
        registerCustomMapIcons(map);

        // Navigation control (zoom buttons, compass, bottom right)
        if (!document.getElementById('ph-map-nav-ctrl-styles')) {
            const navStyle = document.createElement('style');
            navStyle.id = 'ph-map-nav-ctrl-styles';
            navStyle.textContent = `
                @media (min-width: 768px) {
                    .maplibregl-ctrl-group {
                        border-radius: 6px !important;
                    }
                    .maplibregl-ctrl-group button {
                        width: 29px !important;
                        height: 29px !important;
                    }
                    .maplibregl-ctrl-zoom-in .maplibregl-ctrl-icon,
                    .maplibregl-ctrl-zoom-out .maplibregl-ctrl-icon {
                        transform: scale(1.0) !important;
                        transform-origin: center center !important;
                    }
                }
                @media (max-width: 767px) {
                    .maplibregl-ctrl-group {
                        border-radius: 8px !important;
                    }
                    .maplibregl-ctrl-group button {
                        width: 58px !important;
                        height: 58px !important;
                    }
                    .maplibregl-ctrl-zoom-in .maplibregl-ctrl-icon,
                    .maplibregl-ctrl-zoom-out .maplibregl-ctrl-icon {
                        transform: scale(1.8) !important;
                        transform-origin: center center !important;
                    }
                }

                /* Prominent, crisp compass needle pointing to True North */
                .maplibregl-ctrl button.maplibregl-ctrl-compass .maplibregl-ctrl-icon {
                    background-image: url("data:image/svg+xml;charset=utf-8,%3Csvg xmlns='http://www.w3.org/2000/svg' width='29' height='29' viewBox='0 0 29 29'%3E%3Cpolygon points='14.5,3.5 19,14 14.5,11.5 10,14' fill='%23EF4444'/%3E%3Cpolygon points='14.5,25.5 19,15 14.5,17.5 10,15' fill='%2394A3B8'/%3E%3Ccircle cx='14.5' cy='14.5' r='1.8' fill='%231E293B'/%3E%3C/svg%3E") !important;
                    background-position: center !important;
                    background-repeat: no-repeat !important;
                    background-size: contain !important;
                    transform-origin: center center !important;
                    transition: transform 0.08s ease-out;
                }
                @media (max-width: 767px) {
                    .maplibregl-ctrl button.maplibregl-ctrl-compass .maplibregl-ctrl-icon {
                        background-size: 38px 38px !important;
                    }
                }
            `;
            document.head.appendChild(navStyle);
        }
        map.addControl(new window.maplibregl.NavigationControl({ showCompass: true, visualizePitch: true }), 'bottom-right');

        const syncPointedCompass = () => {
            const compassIcon = container.querySelector('.maplibregl-ctrl-compass .maplibregl-ctrl-icon');
            if (compassIcon) {
                const b = map.getBearing();
                const p = map.getPitch();
                compassIcon.style.transform = `rotate(${-b}deg) rotateX(${p}deg)`;
            }
        };
        map.on('rotate', syncPointedCompass);
        map.on('pitch', syncPointedCompass);
        map.on('move', syncPointedCompass);
        map.on('load', syncPointedCompass);
        syncPointedCompass();

        // Observer Pin Icon - Centered on Coordinate
        const observerEl = document.createElement('div');
        observerEl.className = 'pointed-observer-pin';
        observerEl.style.boxSizing = 'border-box';
        observerEl.style.width = '28px';
        observerEl.style.height = '28px';
        observerEl.style.margin = '0';
        observerEl.style.background = '#DC2626';
        observerEl.style.border = '3px solid #FFFFFF';
        observerEl.style.borderRadius = '50%';
        observerEl.style.display = 'flex';
        observerEl.style.alignItems = 'center';
        observerEl.style.justifyContent = 'center';
        observerEl.style.boxShadow = '0 3px 8px rgba(0,0,0,0.45)';
        observerEl.style.cursor = 'move';
        observerEl.style.pointerEvents = 'auto';
        observerEl.innerHTML = '<div style="width:7px; height:7px; background:#FFFFFF; border-radius:50%; pointer-events:none;"></div>';

        observerEl.addEventListener('mousedown', function () {
            isInteractingWithObserver = true;
            clearFarthestVisibleLine();
        });
        observerEl.addEventListener('touchstart', function () {
            isInteractingWithObserver = true;
            clearFarthestVisibleLine();
        });

        observerMarker = new window.maplibregl.Marker({
            element: observerEl,
            draggable: true
        })
        .setLngLat([currentLon, currentLat])
        .addTo(map);

        observerMarker.on('dragstart', function () {
            isInteractingWithObserver = true;
            clearFarthestVisibleLine();
            observerEl.style.cursor = 'grabbing';
        });

        observerMarker.on('drag', function () {
            isInteractingWithObserver = true;
            clearFarthestVisibleLine();
            const pos = observerMarker.getLngLat();
            const [cLat, cLon] = clampToConus(pos.lat, pos.lng);
            currentLat = cLat;
            currentLon = cLon;
            observerMarker.setLngLat([currentLon, currentLat]);
            updateArrowAndSector(true);
            if (onLocationPickedCb) {
                onLocationPickedCb(currentLat, currentLon);
            }
        });

        observerMarker.on('dragend', function () {
            observerEl.style.cursor = 'move';
            setTimeout(() => {
                isInteractingWithObserver = false;
            }, 300);
        });

        // Click anywhere on map to reposition observer (ONLY if not interacting with handle or marker)
        map.on('click', function (e) {
            if (isInteractingWithHandle || isInteractingWithObserver) {
                return;
            }
            clearFarthestVisibleLine();
            const [cLat, cLon] = clampToConus(e.lngLat.lat, e.lngLat.lng);
            currentLat = cLat;
            currentLon = cLon;
            if (observerMarker) {
                observerMarker.setLngLat([currentLon, currentLat]);
            }
            updateArrowAndSector(true);
            if (onLocationPickedCb) {
                onLocationPickedCb(currentLat, currentLon);
            }
        });

        map.on('zoom', function () {
            updateArrowAndSector(true);
        });

        // Defensive check: if camera ever penetrates terrain into NaN coordinates, auto-recover
        map.on('move', function () {
            const center = map.getCenter();
            if (!center || isNaN(center.lat) || isNaN(center.lng)) {
                console.warn("[PointedMap] Detected NaN center during move, auto-recovering...");
                recoverMapState(null, null, null);
            }
        });

        map.on('load', async function () {
            isLoaded = true;
            registerCustomMapIcons(map);
            updateArrowAndSector(true);

            const configToApply = pendingPmTilesConfig || window._lastPointedMapPmTilesConfig || window._lastPmTilesConfig;
            if (configToApply) {
                try {
                    await window.pointedMap.setPmTilesLayers(configToApply);
                } catch (e) {
                    console.warn("[PointedMap] Error applying pending PMTiles:", e);
                }
            }
            if (selectedBaseLayer) {
                await window.pointedMap.setBaseLayer(selectedBaseLayer);
            }
            if (map.getLayer('padus-layer')) {
                map.setLayoutProperty('padus-layer', 'visibility', isPadUsVisible ? 'visible' : 'none');
            }

            if (pendingFarthestUpdate) {
                window.pointedMap.setFarthestVisibleLine(
                    pendingFarthestUpdate.targetLat,
                    pendingFarthestUpdate.targetLon,
                    pendingFarthestUpdate.distKm,
                    pendingFarthestUpdate.elevM,
                    pendingFarthestUpdate.bearing
                );
                pendingFarthestUpdate = null;
            }
        });

        // Invalidate map size on window/container resize
        if (window.ResizeObserver && !container._mapObserver) {
            container._mapObserver = new ResizeObserver(() => {
                if (map) map.resize();
            });
            container._mapObserver.observe(container);
        }
    };

    window.pointedMap.clearFarthestVisibleLine = clearFarthestVisibleLine;

    window.pointedMap.setFarthestVisibleLine = function (targetLat, targetLon, distKm, elevM, bearing) {
        if (!map) return;
        clearFarthestVisibleLine();

        if (distKm == null || distKm < 1.0) {
            return;
        }

        if (!isLoaded) {
            pendingFarthestUpdate = { targetLat, targetLon, distKm, elevM, bearing };
            return;
        }

        const sightBearing = (bearing != null && !isNaN(bearing)) ? bearing : currentBearing;

        // Generate dense points along the exact same ray and bearing as the dashed direction line
        // so that the solid line and dashed line are 100% coincident with zero divergence.
        // generateRayPath(lat, lon, distanceKm, bearingDeg, stepKm)
        const solidPoints = generateRayPath(currentLat, currentLon, distKm, sightBearing, 2.0);
        const endPt = solidPoints[solidPoints.length - 1]; // [lat, lon]
        const lineCoords = solidPoints.map(pt => [pt[1], pt[0]]); // [lng, lat]

        // Update GeoJSON source for farthest visible line
        if (map.getSource('farthest-line-source')) {
            map.getSource('farthest-line-source').setData({
                type: "Feature",
                geometry: {
                    type: "LineString",
                    coordinates: lineCoords
                }
            });
        }

        // Draw small dot at the end, exactly on the line
        const dotEl = document.createElement('div');
        dotEl.className = 'pointed-farthest-dot';
        dotEl.style.boxSizing = 'border-box';
        dotEl.style.width = '12px';
        dotEl.style.height = '12px';
        dotEl.style.margin = '0';
        dotEl.style.background = '#00BFFF';
        dotEl.style.border = '2px solid #FFFFFF';
        dotEl.style.borderRadius = '50%';
        dotEl.style.boxShadow = '0 2px 6px rgba(0,0,0,0.5)';
        dotEl.style.cursor = 'pointer';

        const stopDotProp = (e) => e.stopPropagation();
        dotEl.addEventListener('mousedown', stopDotProp);
        dotEl.addEventListener('touchstart', stopDotProp);
        dotEl.addEventListener('click', stopDotProp);

        const distMiles = (distKm * 0.621371).toFixed(1);
        const elevFt = Math.round(elevM * 3.28084);
        const popupContent = `
            <div style="font-size:12px; line-height:1.45; color:#0F172A; font-family:Inter,sans-serif; padding:2px;">
                <div style="font-weight:700; color:#0284C7; margin-bottom:2px;">Farthest Visible Terrain Feature</div>
                <div>Distance: <b>${distKm.toFixed(1)} km</b> (${distMiles} mi)</div>
                <div>Elevation: <b>${Math.round(elevM)} m</b> (${elevFt} ft)</div>
            </div>`;

        const popup = new window.maplibregl.Popup({ offset: [0, -8], closeButton: false, closeOnClick: false })
            .setHTML(popupContent);

        dotEl.addEventListener('mouseenter', () => popup.addTo(map));
        dotEl.addEventListener('mouseleave', () => popup.remove());

        farthestVisibleDot = new window.maplibregl.Marker({ element: dotEl })
            .setLngLat([endPt[1], endPt[0]])
            .setPopup(popup)
            .addTo(map);
    };

    window.pointedMap.setLocation = function (lat, lon, panTo) {
        clearFarthestVisibleLine();
        const [cLat, cLon] = clampToConus(lat, lon);
        currentLat = cLat;
        currentLon = cLon;
        if (observerMarker) {
            observerMarker.setLngLat([currentLon, currentLat]);
        }
        if (panTo && map) {
            map.panTo([currentLon, currentLat]);
        }
        updateArrowAndSector(true);
    };

    window.pointedMap.setDirection = function (bearing) {
        clearFarthestVisibleLine();
        currentBearing = normalizeAngle(bearing);
        updateArrowAndSector(true);
    };

    window.pointedMap.setFieldOfView = function (fov) {
        currentFov = fov;
        updateArrowAndSector(true);
    };

    window.pointedMap.invalidateSize = function () {
        if (!map) return;
        function doResize() {
            if (map) {
                map.resize();
                updateArrowAndSector(true);
            }
        }
        doResize();
        if (typeof requestAnimationFrame === 'function') {
            requestAnimationFrame(doResize);
        }
        setTimeout(doResize, 60);
        setTimeout(doResize, 180);
    };

    function recreateMap(lat, lon) {
        if (!mapContainerElement) return;
        try {
            if (map) {
                try { map.remove(); } catch (e) { }
                map = null;
            }
        } catch (e) { }

        try {
            mapContainerElement.innerHTML = '';
        } catch (e) { }

        isLoaded = false;
        const initLat = (typeof lat === 'number' && !isNaN(lat)) ? lat : currentLat;
        const initLon = (typeof lon === 'number' && !isNaN(lon)) ? lon : currentLon;

        window.pointedMap.init(
            mapContainerElement,
            { lat: initLat, lon: initLon, bearing: currentBearing, fov: currentFov },
            onLocationPickedCb,
            onDirectionChangedCb
        );
        const configToApply = pendingPmTilesConfig || window._lastPointedMapPmTilesConfig || window._lastPmTilesConfig;
        if (configToApply) {
            window.pointedMap.setPmTilesLayers(configToApply);
        }
        if (selectedBaseLayer) {
            window.pointedMap.setBaseLayer(selectedBaseLayer);
        }
    }

    function recoverMapState(centerLon, centerLat, zoom) {
        let targetLon = (typeof centerLon === 'number' && !isNaN(centerLon)) ? centerLon : currentLon;
        let targetLat = (typeof centerLat === 'number' && !isNaN(centerLat)) ? centerLat : currentLat;
        if (typeof targetLon !== 'number' || isNaN(targetLon) || typeof targetLat !== 'number' || isNaN(targetLat)) {
            targetLon = -110.7884;
            targetLat = 32.4431;
        }

        if (!map) {
            recreateMap(targetLat, targetLon);
            return;
        }

        try {
            // 1. Immediately halt any active momentum / ease animations
            map.stop();

            // 2. Unload the 3D elevation mesh
            try { map.setTerrain(null); } catch (e) { }

            // 3. Force jump to safe top-down 2D
            map.jumpTo({
                center: [targetLon, targetLat],
                zoom: (typeof zoom === 'number' && !isNaN(zoom)) ? zoom : 11,
                pitch: 0,
                bearing: 0
            });

            // 4. If map state is still degenerate or NaN, recreate the map
            const center = map.getCenter();
            const pitch = map.getPitch();
            if (!center || isNaN(center.lat) || isNaN(center.lng) || isNaN(pitch) || pitch !== 0) {
                console.warn("[PointedMap] Recovering via recreateMap due to NaN transform state");
                recreateMap(targetLat, targetLon);
                return;
            }

            // 5. Force canvas resize and repaint
            setTimeout(function () {
                try {
                    map.resize();
                    map.triggerRepaint();
                } catch (e) {
                    recreateMap(targetLat, targetLon);
                }
            }, 50);
        } catch (err) {
            console.warn("[PointedMap] Error in recoverMapState, recreating map:", err);
            recreateMap(targetLat, targetLon);
        }
    }

    window.pointedMap.toggle3d = async function (force2d) {
        if (!map) {
            recreateMap(currentLat, currentLon);
            return false;
        }
        let currentPitch = map.getPitch();
        let center = map.getCenter();
        const isDegenerate = isNaN(currentPitch) || !center || isNaN(center.lat) || isNaN(center.lng);
        if (isDegenerate) {
            console.warn("[PointedMap] Map is degenerate in toggle3d; recreating clean 2D map");
            recreateMap(currentLat, currentLon);
            return false;
        }

        const isCurrently3d = (force2d === true) ? true : (force2d === false ? false : (currentPitch > 20));

        try {
            map.dragRotate.enable();
            map.touchPitch.enable();
        } catch (e) { }

        if (isCurrently3d) {
            // Toggling 3D OFF: unload elevation mesh and reset to flat 2D
            recoverMapState(currentLon, currentLat, null);
            return false;
        } else {
            // Toggling 3D ON: enable terrain, and pitch along azimuth
            // 1. Auto-discover terrain source if not yet set or missing
            if (!activeTerrainSourceId || !map.getSource(activeTerrainSourceId)) {
                try {
                    const styleSources = (map.getStyle() && map.getStyle().sources) || {};
                    for (const [sid, sDef] of Object.entries(styleSources)) {
                        if (sDef && sDef.type === 'raster-dem') {
                            activeTerrainSourceId = sid;
                            break;
                        }
                    }
                    if (!activeTerrainSourceId) {
                        for (const [sid, sDef] of Object.entries(styleSources)) {
                            const sidLower = sid.toLowerCase();
                            if (sidLower.includes('terrain') || sidLower.includes('dem') || sidLower.includes('elevation')) {
                                activeTerrainSourceId = sid;
                                break;
                            }
                        }
                    }
                } catch (e) { }
            }

            // 2. If still missing and in PMTiles mode, try loading pending config
            if ((!activeTerrainSourceId || !map.getSource(activeTerrainSourceId)) && selectedBaseLayer === 'pmtiles') {
                const cfg = pendingPmTilesConfig || window._lastPointedMapPmTilesConfig || window._lastPmTilesConfig;
                if (cfg) {
                    try {
                        await window.pointedMap.setPmTilesLayers(cfg);
                    } catch (e) { }
                }
            }

            // 3. Apply terrain mesh
            if (activeTerrainSourceId && map.getSource(activeTerrainSourceId)) {
                try {
                    map.setTerrain({ source: activeTerrainSourceId, exaggeration: 1.25 });
                } catch (e) {
                    console.warn("[PointedMap] Error applying terrain in toggle3d:", e);
                }
            }

            // 4. Ensure hillshade layers are visible in PMTiles mode
            if (selectedBaseLayer === 'pmtiles') {
                try {
                    const styleLayers = (map.getStyle() && map.getStyle().layers) || [];
                    styleLayers.forEach(l => {
                        if (l && (l.type === 'hillshade' || (l.id && l.id.toLowerCase().includes('hillshade')))) {
                            if (map.getLayer(l.id)) {
                                map.setLayoutProperty(l.id, 'visibility', 'visible');
                            }
                        }
                    });
                } catch (e) { }
            }

            map.easeTo({
                pitch: 65,
                bearing: currentBearing,
                duration: 800
            });
            return true;
        }
    };

    window.pointedMap.resetView = function () {
        // Guaranteed 100% recovery by tearing down and creating a fresh map instance
        recreateMap(currentLat, currentLon);
    };

    window.pointedMap.is3d = function () {
        return map ? (map.getPitch() > 25) : false;
    };
})();
