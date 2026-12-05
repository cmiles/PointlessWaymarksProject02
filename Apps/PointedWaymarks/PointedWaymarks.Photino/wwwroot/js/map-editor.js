/**
 * PointedWaymarks Map Editor - MapLibre GL Interactive Track & Waypoint Editing Engine
 */
(function () {
    window.PointedWaymarksMap = window.PointedWaymarksMap || {};

    let map = null;
    let isInitialized = false;
    let callbacks = {};
    let options = {};

    // Current State
    let activeFileId = null;
    let activeTrackId = null;
    let activeWaypointId = null;
    let isTrackEditing = false;
    let isBoxSelectMode = false;
    let isAddWaypointMode = false;

    // Track editing data
    let editPoints = []; // [{ index, lat, lon, ele, isSelected }]
    let selectedPointIndices = new Set();
    let lastClickedVertexIndex = -1;

    // Drag state
    let isDraggingVertex = false;
    let isDraggingWaypoint = false;
    let draggedWaypointId = null;
    let dragStartPos = null;
    let dragStartPointsState = []; // [{ index, lat, lon }]
    let isCreatingMidpoint = false;
    let insertedMidpointIndex = -1;

    // Box selection state
    let isBoxSelecting = false;
    let boxSelectStart = null;
    let boxSelectElement = null;

    // Hover scrub marker
    let hoverScrubMarker = null;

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

    // Default Base Style with all standard online raster layers & public lands
    const DEFAULT_BASE_STYLE = {
        version: 8,
        glyphs: 'https://demotiles.maplibre.org/font/{fontstack}/{range}.pbf',
        sources: {
            'topo-source': {
                type: 'raster',
                tiles: [
                    'https://server.arcgisonline.com/ArcGIS/rest/services/World_Topo_Map/MapServer/tile/{z}/{y}/{x}'
                ],
                tileSize: 256,
                attribution: 'Tiles © Esri',
                maxzoom: 19
            },
            'osm-source': {
                type: 'raster',
                tiles: [
                    'https://tile.openstreetmap.org/{z}/{x}/{y}.png'
                ],
                tileSize: 256,
                attribution: '© OpenStreetMap contributors',
                maxzoom: 19
            },
            'satellite-source': {
                type: 'raster',
                tiles: [
                    'https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}'
                ],
                tileSize: 256,
                attribution: 'Tiles © Esri',
                maxzoom: 18
            },
            'quads-source': {
                type: 'raster',
                tiles: [
                    'https://services.arcgisonline.com/ArcGIS/rest/services/USA_Topo_Maps/MapServer/tile/{z}/{y}/{x}'
                ],
                tileSize: 256,
                attribution: 'USGS / Esri',
                maxzoom: 15
            },
            'opentopo-source': {
                type: 'raster',
                tiles: [
                    'https://a.tile.opentopomap.org/{z}/{x}/{y}.png',
                    'https://b.tile.opentopomap.org/{z}/{x}/{y}.png',
                    'https://c.tile.opentopomap.org/{z}/{x}/{y}.png'
                ],
                tileSize: 256,
                attribution: '© OpenTopoMap (CC-BY-SA)',
                maxzoom: 17
            },
            'hybrid-reference-source': {
                type: 'raster',
                tiles: [
                    'https://server.arcgisonline.com/ArcGIS/rest/services/Reference/World_Boundaries_and_Places/MapServer/tile/{z}/{y}/{x}'
                ],
                tileSize: 256,
                attribution: 'Esri Labels',
                maxzoom: 18
            },
            'padus-source': {
                type: 'raster',
                tiles: [
                    'https://gis.blm.gov/arcgis/rest/services/lands/BLM_Natl_SMA_Cached_without_PriUnk/MapServer/tile/{z}/{y}/{x}'
                ],
                tileSize: 256,
                attribution: 'BLM / USFS / NPS / State Lands',
                maxzoom: 18
            },
            'pw-tracks-source': {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            },
            'pw-waypoints-source': {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            },
            'pw-edit-vertices-source': {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            },
            'pw-edit-midpoints-source': {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            }
        },
        layers: [
            {
                id: 'topo-layer',
                type: 'raster',
                source: 'topo-source',
                layout: { visibility: 'visible' },
                paint: { 'raster-opacity': 1.0 }
            },
            {
                id: 'osm-layer',
                type: 'raster',
                source: 'osm-source',
                layout: { visibility: 'none' },
                paint: { 'raster-opacity': 1.0 }
            },
            {
                id: 'satellite-layer',
                type: 'raster',
                source: 'satellite-source',
                layout: { visibility: 'none' },
                paint: { 'raster-opacity': 1.0 }
            },
            {
                id: 'quads-layer',
                type: 'raster',
                source: 'quads-source',
                layout: { visibility: 'none' },
                paint: { 'raster-opacity': 1.0 }
            },
            {
                id: 'opentopo-layer',
                type: 'raster',
                source: 'opentopo-source',
                layout: { visibility: 'none' },
                paint: { 'raster-opacity': 1.0 }
            },
            {
                id: 'hybrid-reference-layer',
                type: 'raster',
                source: 'hybrid-reference-source',
                layout: { visibility: 'none' },
                paint: { 'raster-opacity': 1.0 }
            },
            {
                id: 'padus-layer',
                type: 'raster',
                source: 'padus-source',
                layout: { visibility: 'none' },
                paint: { 'raster-opacity': 0.35 }
            },

            // 1. Tracks Casing & Core
            {
                id: 'pw-tracks-casing',
                type: 'line',
                source: 'pw-tracks-source',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round'
                },
                paint: {
                    'line-color': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], '#F59E0B',
                        '#000000'
                    ],
                    'line-width': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 10,
                        4.5
                    ],
                    'line-opacity': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 0.95,
                        0.7
                    ]
                }
            },
            {
                id: 'pw-tracks-line',
                type: 'line',
                source: 'pw-tracks-source',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round'
                },
                paint: {
                    'line-color': ['coalesce', ['get', 'color'], '#0284C7'],
                    'line-width': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 5.5,
                        3
                    ]
                }
            },

            // 2. Waypoints Halo, Circle & Labels
            {
                id: 'pw-waypoints-halo',
                type: 'circle',
                source: 'pw-waypoints-source',
                paint: {
                    'circle-radius': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 12,
                        8
                    ],
                    'circle-color': '#FFFFFF',
                    'circle-opacity': 0.95,
                    'circle-stroke-width': 1.5,
                    'circle-stroke-color': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], '#D97706',
                        '#0F172A'
                    ]
                }
            },
            {
                id: 'pw-waypoints-circle',
                type: 'circle',
                source: 'pw-waypoints-source',
                paint: {
                    'circle-radius': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 8,
                        5.5
                    ],
                    'circle-color': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], '#F59E0B',
                        ['coalesce', ['get', 'color'], '#0284C7']
                    ],
                    'circle-stroke-width': 1.5,
                    'circle-stroke-color': '#FFFFFF'
                }
            },
            {
                id: 'pw-waypoints-label',
                type: 'symbol',
                source: 'pw-waypoints-source',
                layout: {
                    'text-field': ['get', 'name'],
                    'text-font': ['Noto Sans Regular'],
                    'text-size': 11,
                    'text-offset': [0, 1.2],
                    'text-anchor': 'top',
                    'text-allow-overlap': true,
                    'text-ignore-placement': true,
                    'text-optional': true
                },
                paint: {
                    'text-color': '#0F172A',
                    'text-halo-color': '#FFFFFF',
                    'text-halo-width': 2
                }
            },

            // 3. Track Edit Layers (Active track vertices & midpoints)
            {
                id: 'pw-edit-vertices-halo',
                type: 'circle',
                source: 'pw-edit-vertices-source',
                paint: {
                    'circle-radius': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 9,
                        6
                    ],
                    'circle-color': '#FFFFFF',
                    'circle-opacity': 0.9
                }
            },
            {
                id: 'pw-edit-vertices-core',
                type: 'circle',
                source: 'pw-edit-vertices-source',
                paint: {
                    'circle-radius': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 7,
                        4.5
                    ],
                    'circle-color': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], '#EF4444',
                        '#0284C7'
                    ],
                    'circle-stroke-width': 1.5,
                    'circle-stroke-color': '#FFFFFF'
                }
            },
            {
                id: 'pw-edit-midpoints-handle',
                type: 'circle',
                source: 'pw-edit-midpoints-source',
                paint: {
                    'circle-radius': 4,
                    'circle-color': '#38BDF8',
                    'circle-opacity': 0.75,
                    'circle-stroke-width': 1.5,
                    'circle-stroke-color': '#FFFFFF'
                }
            }
        ]
    };

    const BASE_RASTER_LAYERS = [
        'topo-layer',
        'osm-layer',
        'satellite-layer',
        'quads-layer',
        'opentopo-layer',
        'hybrid-reference-layer'
    ];

    let currentBaseLayer = 'topo';
    let activePmTileLayerIds = [];
    let activePmTileSourceIds = [];
    let pendingPmTilesConfig = null;
    let activeTerrainSourceId = null;
    let pmTilesApplySeq = 0;

    function init(container, opts, cb) {
        options = opts || {};
        callbacks = cb || {};

        if (map) {
            map.remove();
            map = null;
        }

        // Register PMTiles protocol if loaded
        if (typeof pmtiles !== 'undefined' && pmtiles.Protocol) {
            try {
                const protocol = new pmtiles.Protocol();
                maplibregl.addProtocol('pmtiles', protocol.tile);
            } catch (e) {
                // Ignore if already added
            }
        }

        const initialLat = (typeof options.lat === 'number' && Number.isFinite(options.lat)) ? options.lat : 36.0535;
        const initialLon = (typeof options.lon === 'number' && Number.isFinite(options.lon)) ? options.lon : -112.1432;
        const initialZoom = (typeof options.zoom === 'number' && Number.isFinite(options.zoom)) ? options.zoom : 13;
        const initialBaseLayer = options.baseLayer || 'topo';

        map = new maplibregl.Map({
            container: container,
            style: DEFAULT_BASE_STYLE,
            center: [initialLon, initialLat],
            zoom: initialZoom,
            pitch: 0,
            bearing: 0,
            antialias: true,
            preserveDrawingBuffer: true
        });

        // Add standard navigation controls
        map.addControl(new maplibregl.NavigationControl({
            visualizePitch: true,
            showZoom: true,
            showCompass: true
        }), 'top-right');

        // Create box selection overlay element
        createBoxSelectElement(container);

        map.on('error', function (e) {
            const errDetail = (e && e.error ? (e.error.message || e.error) : JSON.stringify(e)) +
                (e && e.sourceId ? ' (source: ' + e.sourceId + ')' : '') +
                (e && e.tile ? ' (tile: ' + JSON.stringify(e.tile.tileID ? e.tile.tileID.canonical : e.tile) + ')' : '');
            if (callbacks.onLog) callbacks.onLog('MapLibre error: ' + errDetail);
            console.warn('[MapEditor] Map error:', e.error);
        });

        map.on('load', function () {
            if (callbacks.onLog) callbacks.onLog('MapLibre load event fired!');
            isInitialized = true;
            registerCustomMapIcons(map);
            setupLayers();
            setupEventHandlers();

            setBaseLayer(initialBaseLayer);
            set3dTerrain(true);
            syncWeatherLayers();

            if (callbacks.onMapReady) {
                callbacks.onMapReady();
            }
        });
    }

    function createBoxSelectElement(container) {
        if (boxSelectElement && boxSelectElement.parentNode) {
            boxSelectElement.parentNode.removeChild(boxSelectElement);
        }
        boxSelectElement = document.createElement('div');
        boxSelectElement.id = 'pw-selection-box';
        boxSelectElement.style.position = 'absolute';
        boxSelectElement.style.border = '2px dashed #38BDF8';
        boxSelectElement.style.backgroundColor = 'rgba(56, 189, 248, 0.2)';
        boxSelectElement.style.pointerEvents = 'none';
        boxSelectElement.style.display = 'none';
        boxSelectElement.style.zIndex = '999';
        container.appendChild(boxSelectElement);
    }

    const OVERLAY_LAYER_IDS = [
        'pw-tracks-casing',
        'pw-tracks-line',
        'pw-waypoints-halo',
        'pw-waypoints-circle',
        'pw-waypoints-label',
        'pw-edit-vertices-halo',
        'pw-edit-vertices-core',
        'pw-edit-midpoints-handle'
    ];

    const WEATHER_LAYER_OVERLAY_TYPES = ['temperature', 'clouds', 'precipitation', 'pressure', 'radar', 'wind'];
    let maptilerApiKey = '';
    try {
        const _savedKey = localStorage.getItem('pointedwaymarks_maptiler_apikey') || localStorage.getItem('pointedhorizons_maptiler_apikey');
        if (_savedKey) maptilerApiKey = _savedKey.trim();
    } catch (e) { }

    const activeWeatherLayers = {}; // type -> layerInstance
    const weatherLayerVisibility = {
        temperature: false,
        wind: false,
        radar: false,
        precipitation: false,
        clouds: false,
        pressure: false
    };

    try {
        if (maptilerApiKey) {
            Object.keys(weatherLayerVisibility).forEach(k => {
                const v = localStorage.getItem('pointedwaymarks_weather_' + k) || localStorage.getItem('pointedhorizons_weather_' + k);
                if (v === 'true') weatherLayerVisibility[k] = true;
            });
        }
    } catch (e) { }

    function ensureMapTilerSdkCompat() {
        if (!map) return;
        if (!map.getSdkConfig) {
            map.getSdkConfig = function () {
                return { apiKey: maptilerApiKey };
            };
        }
        if (!map.getMaptilerSessionId) {
            map.getMaptilerSessionId = function () {
                return "";
            };
        }
        if (!map.isGlobeProjection) {
            map.isGlobeProjection = function () {
                return false;
            };
        }
        if (!map.telemetry) {
            map.telemetry = {
                registerModule: function () { },
                track: function () { }
            };
        }
        if (typeof window !== 'undefined') {
            window.maptilersdk = window.maptilersdk || {};
            window.maptilersdk.config = window.maptilersdk.config || {};
            if (maptilerApiKey) {
                window.maptilersdk.config.apiKey = maptilerApiKey;
            }
        }
    }

    function getWeatherAnchorLayer() {
        return 'pw-tracks-casing';
    }

    function wrapWeatherLayerForMapLibre(layerInstance) {
        if (!layerInstance) return layerInstance;

        const origPrerender = layerInstance.prerender;
        if (typeof origPrerender === 'function') {
            layerInstance.prerender = function (gl, matrix) {
                let wrappedMatrix = matrix;
                if (matrix && !matrix.defaultProjectionData) {
                    const mainMat = (matrix.length !== undefined) ? Array.from(matrix) : matrix;
                    wrappedMatrix = {
                        defaultProjectionData: {
                            mainMatrix: mainMat
                        }
                    };
                }
                try {
                    return origPrerender.call(this, gl, wrappedMatrix);
                } catch (e) {
                    return undefined;
                }
            };
        }

        const origRender = layerInstance.render;
        if (typeof origRender === 'function') {
            layerInstance.render = function (gl, matrix) {
                let wrappedMatrix = matrix;
                if (matrix && !matrix.defaultProjectionData) {
                    const mainMat = (matrix.length !== undefined) ? Array.from(matrix) : matrix;
                    wrappedMatrix = {
                        defaultProjectionData: {
                            mainMatrix: mainMat
                        }
                    };
                }
                try {
                    return origRender.call(this, gl, wrappedMatrix);
                } catch (e) {
                    return undefined;
                }
            };
        }

        return layerInstance;
    }

    function createWeatherLayerInstance(type) {
        if (typeof window === 'undefined' || !window.maptilerweather) {
            console.warn('[MapEditor] maptilerweather library is not available');
            return null;
        }

        const mw = window.maptilerweather;
        switch (type.toLowerCase()) {
            case 'temperature':
            case 'temp':
                return new mw.TemperatureLayer({
                    id: 'maptiler-weather-temperature',
                    opacity: 0.7
                });
            case 'wind':
                return new mw.WindLayer({
                    id: 'maptiler-weather-wind',
                    colorramp: (mw.ColorRamp && mw.ColorRamp.builtin && mw.ColorRamp.builtin.NULL) ? mw.ColorRamp.builtin.NULL : undefined,
                    color: [255, 255, 255, 60],
                    fastColor: [255, 255, 255, 255]
                });
            case 'radar':
                return new mw.RadarLayer({
                    id: 'maptiler-weather-radar',
                    opacity: 0.8
                });
            case 'precipitation':
            case 'rain_snow':
            case 'precip':
                return new mw.PrecipitationLayer({
                    id: 'maptiler-weather-precipitation',
                    opacity: 0.8
                });
            case 'clouds':
            case 'cloud':
            case 'cloud_cover':
                return new mw.RadarLayer({
                    id: 'maptiler-weather-clouds',
                    colorramp: mw.ColorRamp.builtin.RADAR_CLOUD,
                    opacity: 0.8
                });
            case 'pressure':
                return new mw.PressureLayer({
                    id: 'maptiler-weather-pressure',
                    opacity: 0.7
                });
            default:
                console.warn('[MapEditor] Unknown weather overlay type:', type);
                return null;
        }
    }

    async function applyWeatherLayer(type, isVisible) {
        if (!map || !isInitialized) return;
        ensureMapTilerSdkCompat();

        const layerId = 'maptiler-weather-' + (type === 'precipitation' ? 'precipitation' : (type === 'clouds' ? 'clouds' : type));

        if (!isVisible || !maptilerApiKey) {
            if (map.getLayer(layerId)) {
                try {
                    map.removeLayer(layerId);
                } catch (e) {
                    console.warn('[MapEditor] Error removing weather layer ' + layerId + ':', e);
                }
            }
            if (activeWeatherLayers[type]) {
                delete activeWeatherLayers[type];
            }
            if (map.triggerRepaint) {
                map.triggerRepaint();
            }
            return;
        }

        if (map.getLayer(layerId)) {
            return;
        }

        if (typeof window === 'undefined' || !window.maptilerweather) {
            console.warn('[MapEditor] maptilerweather library not loaded yet');
            return;
        }

        try {
            const rawLayer = createWeatherLayerInstance(type);
            if (!rawLayer) return;
            const layerInstance = wrapWeatherLayerForMapLibre(rawLayer);

            const beforeId = getWeatherAnchorLayer();
            if (beforeId && map.getLayer(beforeId)) {
                map.addLayer(layerInstance, beforeId);
            } else {
                map.addLayer(layerInstance);
            }

            if (layerInstance.animateByFactor) {
                try {
                    layerInstance.animateByFactor(3600);
                } catch (e) { }
            }

            activeWeatherLayers[type] = layerInstance;
            ensureOverlayLayerPositions();
            if (map.triggerRepaint) {
                map.triggerRepaint();
            }
        } catch (e) {
            console.warn('[MapEditor] Error adding weather overlay ' + type + ':', e);
        }
    }

    function syncWeatherLayers() {
        if (!map || !isInitialized) return;
        ensureMapTilerSdkCompat();
        Object.keys(weatherLayerVisibility).forEach(type => {
            applyWeatherLayer(type, weatherLayerVisibility[type]);
        });
        ensureOverlayLayerPositions();
    }

    function turnOffAllWeatherOverlays() {
        Object.keys(weatherLayerVisibility).forEach(type => {
            weatherLayerVisibility[type] = false;
            try { localStorage.setItem('pointedwaymarks_weather_' + type, 'false'); } catch (e) { }
            applyWeatherLayer(type, false);
        });
        if (map && map.triggerRepaint) {
            map.triggerRepaint();
        }
    }

    function setMapTilerApiKey(key) {
        const trimmed = (key || '').trim();
        const changed = (trimmed !== maptilerApiKey);
        maptilerApiKey = trimmed;
        try {
            if (maptilerApiKey) {
                localStorage.setItem('pointedwaymarks_maptiler_apikey', maptilerApiKey);
            } else {
                localStorage.removeItem('pointedwaymarks_maptiler_apikey');
            }
        } catch (e) { }

        ensureMapTilerSdkCompat();
        if (changed) {
            turnOffAllWeatherOverlays();
        }
    }

    function setWeatherOverlayVisible(type, visible) {
        if (!type) return;
        let norm = type.toLowerCase();
        if (norm === 'rain_snow') norm = 'precipitation';
        if (norm === 'cloud_cover') norm = 'clouds';
        weatherLayerVisibility[norm] = !!visible;
        try {
            localStorage.setItem('pointedwaymarks_weather_' + norm, visible ? 'true' : 'false');
        } catch (e) { }

        applyWeatherLayer(norm, !!visible);
    }

    function getWeatherOverlayVisible(type) {
        if (!type) return false;
        let norm = type.toLowerCase();
        if (norm === 'rain_snow') norm = 'precipitation';
        if (norm === 'cloud_cover') norm = 'clouds';
        return !!weatherLayerVisibility[norm];
    }

    function ensureOverlayLayerPositions() {
        if (!map) return;
        WEATHER_LAYER_OVERLAY_TYPES.forEach(type => {
            const layerId = 'maptiler-weather-' + (type === 'precipitation' ? 'precipitation' : (type === 'clouds' ? 'clouds' : type));
            if (map.getLayer(layerId) && map.getLayer('pw-tracks-casing')) {
                try {
                    map.moveLayer(layerId, 'pw-tracks-casing');
                } catch (e) { }
            }
        });
        OVERLAY_LAYER_IDS.forEach(id => {
            if (map.getLayer(id)) {
                try {
                    map.moveLayer(id);
                } catch (e) { }
            }
        });
    }

    function setupLayers() {
        if (!map) return;

        // 1. Tracks Source and Layers
        if (!map.getSource('pw-tracks-source')) {
            map.addSource('pw-tracks-source', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });
        }
        if (!map.getLayer('pw-tracks-casing')) {
            map.addLayer({
                id: 'pw-tracks-casing',
                type: 'line',
                source: 'pw-tracks-source',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round'
                },
                paint: {
                    'line-color': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], '#F59E0B',
                        '#000000'
                    ],
                    'line-width': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 10,
                        4.5
                    ],
                    'line-opacity': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 0.95,
                        0.7
                    ]
                }
            });
        }
        if (!map.getLayer('pw-tracks-line')) {
            map.addLayer({
                id: 'pw-tracks-line',
                type: 'line',
                source: 'pw-tracks-source',
                layout: {
                    'line-join': 'round',
                    'line-cap': 'round'
                },
                paint: {
                    'line-color': ['coalesce', ['get', 'color'], '#0284C7'],
                    'line-width': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 5.5,
                        3
                    ]
                }
            });
        }

        // 2. Waypoints Source and Layers
        if (!map.getSource('pw-waypoints-source')) {
            map.addSource('pw-waypoints-source', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });
        }
        if (!map.getLayer('pw-waypoints-halo')) {
            map.addLayer({
                id: 'pw-waypoints-halo',
                type: 'circle',
                source: 'pw-waypoints-source',
                paint: {
                    'circle-radius': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 12,
                        8
                    ],
                    'circle-color': '#FFFFFF',
                    'circle-opacity': 0.95,
                    'circle-stroke-width': 1.5,
                    'circle-stroke-color': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], '#D97706',
                        '#0F172A'
                    ]
                }
            });
        }
        if (!map.getLayer('pw-waypoints-circle')) {
            map.addLayer({
                id: 'pw-waypoints-circle',
                type: 'circle',
                source: 'pw-waypoints-source',
                paint: {
                    'circle-radius': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 8,
                        5.5
                    ],
                    'circle-color': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], '#F59E0B',
                        ['coalesce', ['get', 'color'], '#0284C7']
                    ],
                    'circle-stroke-width': 1.5,
                    'circle-stroke-color': '#FFFFFF'
                }
            });
        }
        if (!map.getLayer('pw-waypoints-label')) {
            map.addLayer({
                id: 'pw-waypoints-label',
                type: 'symbol',
                source: 'pw-waypoints-source',
                layout: {
                    'text-field': ['get', 'name'],
                    'text-font': ['Noto Sans Regular'],
                    'text-size': 11,
                    'text-offset': [0, 1.2],
                    'text-anchor': 'top',
                    'text-allow-overlap': true,
                    'text-ignore-placement': true,
                    'text-optional': true
                },
                paint: {
                    'text-color': '#0F172A',
                    'text-halo-color': '#FFFFFF',
                    'text-halo-width': 2
                }
            });
        }

        // 3. Track Edit Layers (Active track vertices & midpoints)
        if (!map.getSource('pw-edit-vertices-source')) {
            map.addSource('pw-edit-vertices-source', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });
        }
        if (!map.getLayer('pw-edit-vertices-halo')) {
            map.addLayer({
                id: 'pw-edit-vertices-halo',
                type: 'circle',
                source: 'pw-edit-vertices-source',
                paint: {
                    'circle-radius': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 9,
                        6
                    ],
                    'circle-color': '#FFFFFF',
                    'circle-opacity': 0.9
                }
            });
        }
        if (!map.getLayer('pw-edit-vertices-core')) {
            map.addLayer({
                id: 'pw-edit-vertices-core',
                type: 'circle',
                source: 'pw-edit-vertices-source',
                paint: {
                    'circle-radius': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], 7,
                        4.5
                    ],
                    'circle-color': [
                        'case',
                        ['boolean', ['get', 'isSelected'], false], '#EF4444',
                        '#0284C7'
                    ],
                    'circle-stroke-width': 1.5,
                    'circle-stroke-color': '#FFFFFF'
                }
            });
        }

        if (!map.getSource('pw-edit-midpoints-source')) {
            map.addSource('pw-edit-midpoints-source', {
                type: 'geojson',
                data: { type: 'FeatureCollection', features: [] }
            });
        }
        if (!map.getLayer('pw-edit-midpoints-handle')) {
            map.addLayer({
                id: 'pw-edit-midpoints-handle',
                type: 'circle',
                source: 'pw-edit-midpoints-source',
                paint: {
                    'circle-radius': 4,
                    'circle-color': '#38BDF8',
                    'circle-opacity': 0.75,
                    'circle-stroke-width': 1.5,
                    'circle-stroke-color': '#FFFFFF'
                }
            });
        }

        ensureOverlayLayerPositions();
        updateEditGeoJson();
    }

    let cameraSaveBeforeUnloadAttached = false;

    function notifyCameraChanged() {
        if (!map || !isInitialized || !callbacks.onMapCameraChanged) return;
        try {
            const center = map.getCenter();
            const zoom = map.getZoom();
            if (!center || !Number.isFinite(center.lat) || !Number.isFinite(center.lng) || !Number.isFinite(zoom)) return;
            callbacks.onMapCameraChanged(center.lat, center.lng, zoom);
        } catch (e) { }
    }

    function setupEventHandlers() {
        if (!map) return;

        // Persist last camera location & zoom whenever panning/zooming settles or window closes
        map.on('moveend', notifyCameraChanged);
        if (!cameraSaveBeforeUnloadAttached) {
            cameraSaveBeforeUnloadAttached = true;
            window.addEventListener('beforeunload', notifyCameraChanged);
        }

        // Pointer move updates Lat/Lon readout
        map.on('mousemove', function (e) {
            if (callbacks.onMapPointerMoved) {
                callbacks.onMapPointerMoved(e.lngLat.lat, e.lngLat.lng);
            }
        });

        // Hover cursor styling
        const waypointInteractiveLayers = ['pw-waypoints-circle', 'pw-waypoints-halo', 'pw-waypoints-label'];
        waypointInteractiveLayers.forEach(id => {
            map.on('mouseenter', id, () => { map.getCanvas().style.cursor = 'pointer'; });
            map.on('mouseleave', id, () => { map.getCanvas().style.cursor = isAddWaypointMode ? 'crosshair' : ''; });

            // Click on Waypoint
            map.on('click', id, function (e) {
                if (isAddWaypointMode || isBoxSelectMode || isDraggingWaypoint || isTrackEditing) return;
                if (e.features && e.features.length > 0) {
                    const feat = e.features[0];
                    const fileId = feat.properties.fileId;
                    const waypointId = feat.properties.waypointId;
                    if (callbacks.onWaypointClicked) {
                        callbacks.onWaypointClicked(fileId, waypointId);
                    }
                }
            });

            // Mousedown on Waypoint (Start Waypoint Drag)
            map.on('mousedown', id, function (e) {
                if (isAddWaypointMode || isBoxSelectMode || isTrackEditing) return;
                if (!e.features || e.features.length === 0) return;

                const feat = e.features[0];
                isDraggingWaypoint = true;
                draggedWaypointId = feat.properties.waypointId;
                const fileId = feat.properties.fileId;
                const startLat = feat.geometry.coordinates[1];
                const startLon = feat.geometry.coordinates[0];
                map.dragPan.disable();
                map.getCanvas().style.cursor = 'grabbing';

                const onMouseMove = function (moveEvent) {
                    // Update waypoint coordinates live in GeoJSON source
                    const src = map.getSource('pw-waypoints-source');
                    if (src && src._data) {
                        const data = src._data;
                        for (let f of data.features) {
                            if (f.properties.waypointId === draggedWaypointId) {
                                f.geometry.coordinates = [moveEvent.lngLat.lng, moveEvent.lngLat.lat];
                                break;
                            }
                        }
                        src.setData(data);
                    }
                };

                const onMouseUp = function (upEvent) {
                    map.off('mousemove', onMouseMove);
                    window.removeEventListener('mouseup', onMouseUp);
                    map.dragPan.enable();
                    map.getCanvas().style.cursor = '';
                    isDraggingWaypoint = false;

                    const endLat = upEvent.lngLat.lat;
                    const endLon = upEvent.lngLat.lng;

                    if (Math.abs(endLat - startLat) > 1e-6 || Math.abs(endLon - startLon) > 1e-6) {
                        if (callbacks.onWaypointMoved) {
                            callbacks.onWaypointMoved(fileId, draggedWaypointId, endLat, endLon);
                        }
                    }
                    draggedWaypointId = null;
                };

                map.on('mousemove', onMouseMove);
                window.addEventListener('mouseup', onMouseUp);
                e.preventDefault();
            });
        });

        // Hover cursor, hover sync & click styling for tracks
        const trackLayers = ['pw-tracks-line', 'pw-tracks-casing'];
        let lastTrackHoverTime = 0;

        trackLayers.forEach(id => {
            map.on('mouseenter', id, () => { if (!isTrackEditing) map.getCanvas().style.cursor = 'pointer'; });
            map.on('mouseleave', id, () => { map.getCanvas().style.cursor = isAddWaypointMode ? 'crosshair' : ''; });

            // Mousemove on track - hover synchronization for selected track
            map.on('mousemove', id, function (e) {
                if (isDraggingVertex || isDraggingWaypoint || isBoxSelecting || isAddWaypointMode) return;
                if (!e.features || e.features.length === 0) return;

                // Check if any feature under cursor is the selected/active track
                const activeFeat = e.features.find(f => f.properties && (f.properties.isSelected === true || f.properties.isSelected === 'true' || f.properties.trackId === activeTrackId));
                if (!activeFeat) return;

                // Retrieve active track coordinates (from editPoints if editing, or from source features)
                let coords = null;
                if (isTrackEditing && editPoints && editPoints.length > 1) {
                    coords = editPoints.map(p => [p.lon, p.lat]);
                } else {
                    const trkSrc = map.getSource('pw-tracks-source');
                    if (trkSrc && trkSrc._data && trkSrc._data.features) {
                        const trkObj = trkSrc._data.features.find(f => f.properties && (f.properties.trackId === activeFeat.properties.trackId || f.properties.isSelected));
                        if (trkObj && trkObj.geometry && trkObj.geometry.coordinates) {
                            coords = trkObj.geometry.coordinates;
                        }
                    }
                    if (!coords && activeFeat.geometry && activeFeat.geometry.coordinates) {
                        coords = activeFeat.geometry.coordinates;
                    }
                }

                if (!coords || coords.length < 2) return;

                const mouseLng = e.lngLat.lng;
                const mouseLat = e.lngLat.lat;

                // Find closest vertex first (fast scan)
                let bestIdx = 0;
                let minDist2 = Infinity;
                for (let i = 0; i < coords.length; i++) {
                    const dLng = coords[i][0] - mouseLng;
                    const dLat = coords[i][1] - mouseLat;
                    const d2 = dLng * dLng + dLat * dLat;
                    if (d2 < minDist2) {
                        minDist2 = d2;
                        bestIdx = i;
                    }
                }

                // Check adjacent segments to project cursor onto track line
                let closestPt = coords[bestIdx];
                let minSegDist2 = minDist2;

                const checkSeg = (p1, p2) => {
                    const dx = p2[0] - p1[0];
                    const dy = p2[1] - p1[1];
                    const len2 = dx * dx + dy * dy;
                    if (len2 === 0) return;
                    let t = ((mouseLng - p1[0]) * dx + (mouseLat - p1[1]) * dy) / len2;
                    t = Math.max(0, Math.min(1, t));
                    const projLng = p1[0] + t * dx;
                    const projLat = p1[1] + t * dy;
                    const segDist2 = (mouseLng - projLng) * (mouseLng - projLng) + (mouseLat - projLat) * (mouseLat - projLat);
                    if (segDist2 < minSegDist2) {
                        minSegDist2 = segDist2;
                        closestPt = [projLng, projLat];
                    }
                };

                if (bestIdx > 0) checkSeg(coords[bestIdx - 1], coords[bestIdx]);
                if (bestIdx < coords.length - 1) checkSeg(coords[bestIdx], coords[bestIdx + 1]);

                // Immediately place/update scrub marker on map
                setHoverScrubPoint(closestPt[1], closestPt[0]);

                // Notify C# (throttled to 35ms)
                const now = performance.now();
                if (now - lastTrackHoverTime > 35) {
                    lastTrackHoverTime = now;
                    if (callbacks.onTrackHovered) {
                        callbacks.onTrackHovered(closestPt[1], closestPt[0]);
                    }
                }
            });

            // Click on Track
            map.on('click', id, function (e) {
                if (isAddWaypointMode || isBoxSelectMode || isDraggingVertex || isDraggingWaypoint || isTrackEditing) return;
                if (e.features && e.features.length > 0) {
                    const feat = e.features[0];
                    const fileId = feat.properties.fileId;
                    const trackId = feat.properties.trackId;
                    if (callbacks.onTrackClicked) {
                        callbacks.onTrackClicked(fileId, trackId);
                    }
                }
            });
        });

        map.on('mouseenter', 'pw-edit-vertices-core', () => { if (isTrackEditing) map.getCanvas().style.cursor = 'grab'; });
        map.on('mouseleave', 'pw-edit-vertices-core', () => { if (isTrackEditing) map.getCanvas().style.cursor = ''; });

        map.on('mouseenter', 'pw-edit-midpoints-handle', () => { map.getCanvas().style.cursor = 'copy'; });
        map.on('mouseleave', 'pw-edit-midpoints-handle', () => { map.getCanvas().style.cursor = ''; });

        // Mousedown on Midpoint Handle (Insert new point & immediately drag)
        map.on('mousedown', 'pw-edit-midpoints-handle', function (e) {
            if (!isTrackEditing || !e.features || e.features.length === 0) return;

            const feat = e.features[0];
            const segIndex = feat.properties.segmentIndex;
            const clickLat = e.lngLat.lat;
            const clickLon = e.lngLat.lng;

            // Insert new point in editPoints array after segIndex
            const newPt = {
                index: segIndex + 1,
                lat: clickLat,
                lon: clickLon,
                ele: (editPoints[segIndex]?.ele || 0),
                isSelected: true
            };

            editPoints.splice(segIndex + 1, 0, newPt);
            reindexEditPoints();

            selectedPointIndices.clear();
            selectedPointIndices.add(segIndex + 1);
            lastClickedVertexIndex = segIndex + 1;

            updateEditGeoJson();

            // Notify C# of insertion
            if (callbacks.onTrackPointInserted) {
                callbacks.onTrackPointInserted(activeFileId, activeTrackId, segIndex + 1, clickLat, clickLon, newPt.ele);
            }

            // Enter vertex drag mode
            startVertexDrag(segIndex + 1, e);
            e.preventDefault();
        });

        // Mousedown on Edit Vertex
        map.on('mousedown', 'pw-edit-vertices-core', function (e) {
            if (!isTrackEditing || !e.features || e.features.length === 0) return;

            const feat = e.features[0];
            const vertexIndex = feat.properties.index;
            const isCtrl = e.originalEvent.ctrlKey || e.originalEvent.metaKey;
            const isShift = e.originalEvent.shiftKey;

            if (isShift && lastClickedVertexIndex >= 0) {
                // Range select from lastClickedVertexIndex to vertexIndex
                const start = Math.min(lastClickedVertexIndex, vertexIndex);
                const end = Math.max(lastClickedVertexIndex, vertexIndex);
                if (!isCtrl) selectedPointIndices.clear();
                for (let i = start; i <= end; i++) {
                    selectedPointIndices.add(i);
                }
            } else if (isCtrl) {
                // Toggle clicked vertex
                if (selectedPointIndices.has(vertexIndex)) {
                    selectedPointIndices.delete(vertexIndex);
                } else {
                    selectedPointIndices.add(vertexIndex);
                }
                lastClickedVertexIndex = vertexIndex;
            } else {
                // If clicked vertex was not already selected, select it exclusively
                if (!selectedPointIndices.has(vertexIndex)) {
                    selectedPointIndices.clear();
                    selectedPointIndices.add(vertexIndex);
                }
                lastClickedVertexIndex = vertexIndex;
            }

            notifySelectionChanged();
            updateEditGeoJson();

            startVertexDrag(vertexIndex, e);
            e.preventDefault();
        });

        // Box Selection Mousedown on Map Canvas (when Box Select Mode is enabled OR Shift is pressed)
        map.getCanvasContainer().addEventListener('mousedown', function (e) {
            const isShift = e.shiftKey;
            if ((isBoxSelectMode || isShift) && !isDraggingVertex && !isDraggingWaypoint && isTrackEditing) {
                startBoxSelection(e);
                e.stopPropagation();
            }
        }, true);

        // Keydown listener for Delete / Backspace and Undo / Redo
        window.addEventListener('keydown', function (e) {
            // Don't intercept if user is typing in a text field
            const target = e.target;
            if (target && (target.tagName === 'INPUT' || target.tagName === 'TEXTAREA')) return;

            // Global Undo / Redo
            if ((e.ctrlKey || e.metaKey) && e.key && e.key.toLowerCase() === 'z') {
                e.preventDefault();
                if (e.shiftKey) {
                    if (callbacks.onRedoRequested) callbacks.onRedoRequested();
                } else {
                    if (callbacks.onUndoRequested) callbacks.onUndoRequested();
                }
                return;
            } else if ((e.ctrlKey || e.metaKey) && e.key && e.key.toLowerCase() === 'y') {
                e.preventDefault();
                if (callbacks.onRedoRequested) callbacks.onRedoRequested();
                return;
            }

            if (!isTrackEditing || selectedPointIndices.size === 0) return;

            if (e.key === 'Delete' || e.key === 'Backspace') {
                e.preventDefault();
                deleteSelectedTrackPoints();
            }
        });
    }

    function startVertexDrag(vertexIndex, e) {
        isDraggingVertex = true;
        map.dragPan.disable();
        map.getCanvas().style.cursor = 'grabbing';

        dragStartPos = { lat: e.lngLat.lat, lon: e.lngLat.lng };
        dragStartPointsState = editPoints.map(p => ({ index: p.index, lat: p.lat, lon: p.lon }));

        const onMouseMove = function (moveEvent) {
            const deltaLat = moveEvent.lngLat.lat - dragStartPos.lat;
            const deltaLon = moveEvent.lngLat.lng - dragStartPos.lon;

            // Move all currently selected points together
            for (let idx of selectedPointIndices) {
                const orig = dragStartPointsState[idx];
                if (orig && editPoints[idx]) {
                    editPoints[idx].lat = orig.lat + deltaLat;
                    editPoints[idx].lon = orig.lon + deltaLon;
                }
            }

            updateEditGeoJson();
            updateActiveTrackGeometry();
        };

        const onMouseUp = function (upEvent) {
            map.off('mousemove', onMouseMove);
            window.removeEventListener('mouseup', onMouseUp);
            map.dragPan.enable();
            map.getCanvas().style.cursor = '';
            isDraggingVertex = false;

            // Collect move results for C#
            const moves = [];
            for (let idx of selectedPointIndices) {
                const orig = dragStartPointsState[idx];
                const curr = editPoints[idx];
                if (orig && curr) {
                    moves.push({
                        index: idx,
                        oldLat: orig.lat,
                        oldLon: orig.lon,
                        newLat: curr.lat,
                        newLon: curr.lon
                    });
                }
            }

            if (moves.length > 0 && callbacks.onTrackPointsMoved) {
                callbacks.onTrackPointsMoved(activeFileId, activeTrackId, JSON.stringify(moves));
            }
        };

        map.on('mousemove', onMouseMove);
        window.addEventListener('mouseup', onMouseUp);
    }

    function startBoxSelection(e) {
        isBoxSelecting = true;
        if (map) map.dragPan.disable();

        if (!boxSelectElement) {
            createBoxSelectElement(map.getContainer());
        }

        const rect = map.getContainer().getBoundingClientRect();
        const startX = e.clientX - rect.left;
        const startY = e.clientY - rect.top;
        boxSelectStart = { x: startX, y: startY, clientX: e.clientX, clientY: e.clientY };

        boxSelectElement.style.left = startX + 'px';
        boxSelectElement.style.top = startY + 'px';
        boxSelectElement.style.width = '0px';
        boxSelectElement.style.height = '0px';
        boxSelectElement.style.display = 'block';

        const onMouseMove = function (moveEvent) {
            const currentX = moveEvent.clientX - rect.left;
            const currentY = moveEvent.clientY - rect.top;

            const minX = Math.min(startX, currentX);
            const minY = Math.min(startY, currentY);
            const width = Math.abs(currentX - startX);
            const height = Math.abs(currentY - startY);

            boxSelectElement.style.left = minX + 'px';
            boxSelectElement.style.top = minY + 'px';
            boxSelectElement.style.width = width + 'px';
            boxSelectElement.style.height = height + 'px';
        };

        const onMouseUp = function (upEvent) {
            window.removeEventListener('mousemove', onMouseMove);
            window.removeEventListener('mouseup', onMouseUp);

            boxSelectElement.style.display = 'none';
            if (map && !isBoxSelectMode) {
                map.dragPan.enable();
            }
            isBoxSelecting = false;

            const endX = upEvent.clientX - rect.left;
            const endY = upEvent.clientY - rect.top;

            const minScreenX = Math.min(startX, endX);
            const maxScreenX = Math.max(startX, endX);
            const minScreenY = Math.min(startY, endY);
            const maxScreenY = Math.max(startY, endY);

            // Ignore tiny click drags
            if (maxScreenX - minScreenX < 5 && maxScreenY - minScreenY < 5) return;

            // Convert corners to lat/lon bounding box
            const p1 = map.unproject([minScreenX, minScreenY]);
            const p2 = map.unproject([maxScreenX, maxScreenY]);

            const minLon = Math.min(p1.lng, p2.lng);
            const maxLon = Math.max(p1.lng, p2.lng);
            const minLat = Math.min(p1.lat, p2.lat);
            const maxLat = Math.max(p1.lat, p2.lat);

            // Select all vertices inside bounding box
            const isCtrl = upEvent.ctrlKey || upEvent.metaKey;
            if (!isCtrl) selectedPointIndices.clear();

            for (let i = 0; i < editPoints.length; i++) {
                const pt = editPoints[i];
                if (pt.lon >= minLon && pt.lon <= maxLon && pt.lat >= minLat && pt.lat <= maxLat) {
                    selectedPointIndices.add(i);
                }
            }

            notifySelectionChanged();
            updateEditGeoJson();
        };

        window.addEventListener('mousemove', onMouseMove);
        window.addEventListener('mouseup', onMouseUp);
        e.preventDefault();
    }

    function deleteSelectedTrackPoints() {
        if (selectedPointIndices.size === 0) return;

        const indicesArray = Array.from(selectedPointIndices).sort((a, b) => a - b);
        if (callbacks.onTrackPointsDeleted) {
            callbacks.onTrackPointsDeleted(activeFileId, activeTrackId, JSON.stringify(indicesArray));
        }

        // Locally remove
        for (let i = indicesArray.length - 1; i >= 0; i--) {
            editPoints.splice(indicesArray[i], 1);
        }
        reindexEditPoints();
        selectedPointIndices.clear();
        lastClickedVertexIndex = -1;

        notifySelectionChanged();
        updateEditGeoJson();
        updateActiveTrackGeometry();
    }

    function reindexEditPoints() {
        for (let i = 0; i < editPoints.length; i++) {
            editPoints[i].index = i;
        }
    }

    function notifySelectionChanged() {
        const arr = Array.from(selectedPointIndices);
        if (callbacks.onTrackPointsSelected) {
            callbacks.onTrackPointsSelected(activeFileId, activeTrackId, JSON.stringify(arr));
        }
    }

    function getActiveTrackCoordinates() {
        if (isTrackEditing && editPoints.length > 0) {
            return editPoints.map(p => [p.lon, p.lat, p.ele || 0]);
        }
        const src = map ? map.getSource('pw-tracks-source') : null;
        if (src && src._data && src._data.features) {
            for (let f of src._data.features) {
                if (activeTrackId && f.properties && f.properties.trackId === activeTrackId) {
                    if (f.geometry && f.geometry.coordinates) {
                        return f.geometry.coordinates;
                    }
                } else if (f.properties && (f.properties.isSelected === true || f.properties.isSelected === 'true')) {
                    if (f.geometry && f.geometry.coordinates) {
                        return f.geometry.coordinates;
                    }
                }
            }
        }
        return null;
    }

    function updateEditGeoJson() {
        if (!map) return;

        let vertexFeatures = [];

        if (isTrackEditing) {
            // 1. Vertices Features in Track Editing Mode
            vertexFeatures = editPoints.map(p => ({
                type: 'Feature',
                geometry: {
                    type: 'Point',
                    coordinates: [p.lon, p.lat]
                },
                properties: {
                    index: p.index,
                    lat: p.lat,
                    lon: p.lon,
                    ele: p.ele || 0,
                    isSelected: selectedPointIndices.has(p.index)
                }
            }));
        } else if (selectedPointIndices.size > 0) {
            // When not editing, highlight all selected track points on the map
            const coords = getActiveTrackCoordinates();
            if (coords) {
                for (let idx of selectedPointIndices) {
                    if (idx >= 0 && idx < coords.length) {
                        const c = coords[idx];
                        vertexFeatures.push({
                            type: 'Feature',
                            geometry: {
                                type: 'Point',
                                coordinates: [c[0], c[1]]
                            },
                            properties: {
                                index: idx,
                                lat: c[1],
                                lon: c[0],
                                ele: c[2] || 0,
                                isSelected: true
                            }
                        });
                    }
                }
            }
        }

        const vertSrc = map.getSource('pw-edit-vertices-source');
        if (vertSrc) {
            vertSrc.setData({
                type: 'FeatureCollection',
                features: vertexFeatures
            });
        }

        // 2. Midpoints Features
        const midpointFeatures = [];
        if (isTrackEditing && editPoints.length > 1) {
            for (let i = 0; i < editPoints.length - 1; i++) {
                const p1 = editPoints[i];
                const p2 = editPoints[i + 1];
                midpointFeatures.push({
                    type: 'Feature',
                    geometry: {
                        type: 'Point',
                        coordinates: [(p1.lon + p2.lon) / 2, (p1.lat + p2.lat) / 2]
                    },
                    properties: {
                        segmentIndex: i
                    }
                });
            }
        }

        const midSrc = map.getSource('pw-edit-midpoints-source');
        if (midSrc) {
            midSrc.setData({
                type: 'FeatureCollection',
                features: midpointFeatures
            });
        }
    }

    function updateActiveTrackGeometry() {
        if (!map || !activeTrackId) return;

        const src = map.getSource('pw-tracks-source');
        if (src && src._data) {
            const data = src._data;
            for (let f of data.features) {
                if (f.properties.trackId === activeTrackId) {
                    f.geometry.coordinates = editPoints.map(p => [p.lon, p.lat]);
                    break;
                }
            }
            src.setData(data);
        }
    }

    // Public API Methods called from C#

    function setMapData(geoJsonTracks, geoJsonWaypoints) {
        if (!map || !map.isStyleLoaded()) {
            setTimeout(() => setMapData(geoJsonTracks, geoJsonWaypoints), 100);
            return;
        }

        setupLayers();

        let trackData = { type: 'FeatureCollection', features: [] };
        if (geoJsonTracks) {
            try {
                trackData = typeof geoJsonTracks === 'string' ? JSON.parse(geoJsonTracks) : geoJsonTracks;
            } catch (e) {
                console.warn('[MapEditor] Error parsing geoJsonTracks:', e);
            }
        }

        let wptData = { type: 'FeatureCollection', features: [] };
        if (geoJsonWaypoints) {
            try {
                wptData = typeof geoJsonWaypoints === 'string' ? JSON.parse(geoJsonWaypoints) : geoJsonWaypoints;
            } catch (e) {
                console.warn('[MapEditor] Error parsing geoJsonWaypoints:', e);
            }
        }

        if (trackData && trackData.features) {
            for (let f of trackData.features) {
                if (f.properties && (f.properties.isSelected === true || f.properties.isSelected === 'true')) {
                    activeTrackId = f.properties.trackId;
                    activeFileId = f.properties.fileId;
                    break;
                }
            }
        }

        const trkSrc = map.getSource('pw-tracks-source');
        if (trkSrc) {
            trkSrc._data = trackData;
            trkSrc.setData(trackData);
        }

        const wptSrc = map.getSource('pw-waypoints-source');
        if (wptSrc) {
            wptSrc._data = wptData;
            wptSrc.setData(wptData);
        }

        ensureOverlayLayerPositions();
        updateEditGeoJson();

        if (callbacks.onLog) {
            const trkCount = (trackData && trackData.features) ? trackData.features.length : 0;
            const wptCount = (wptData && wptData.features) ? wptData.features.length : 0;
            callbacks.onLog(`[MapEditor] Map data updated: ${trkCount} tracks, ${wptCount} waypoints`);
        }
    }

    function setTrackEditingMode(enabled, fileId, trackId, pointsJson) {
        isTrackEditing = enabled;
        activeFileId = fileId;
        activeTrackId = trackId;

        if (enabled && pointsJson) {
            const pts = typeof pointsJson === 'string' ? JSON.parse(pointsJson) : pointsJson;
            editPoints = pts.map((p, idx) => ({
                index: idx,
                lat: p.lat || p.Latitude,
                lon: p.lon || p.Longitude,
                ele: p.ele || p.Elevation || 0
            }));
            selectedPointIndices.clear();
            lastClickedVertexIndex = -1;
        } else {
            editPoints = [];
            selectedPointIndices.clear();
        }

        updateEditGeoJson();
    }

    function setSelectedTrackPoints(indices) {
        selectedPointIndices.clear();
        if (Array.isArray(indices)) {
            for (let idx of indices) {
                selectedPointIndices.add(idx);
            }
        }
        updateEditGeoJson();
    }

    function setBoxSelectMode(enabled) {
        isBoxSelectMode = enabled;
        if (map) {
            map.getCanvas().style.cursor = enabled ? 'crosshair' : '';
            if (enabled) {
                map.dragPan.disable();
            } else if (!isBoxSelecting) {
                map.dragPan.enable();
            }
        }
    }

    function setAddWaypointMode(enabled) {
        isAddWaypointMode = enabled;
        if (map) {
            map.getCanvas().style.cursor = enabled ? 'crosshair' : '';
        }
    }

    function setHoverScrubPoint(lat, lon) {
        if (!map) return;

        if (!hoverScrubMarker) {
            const el = document.createElement('div');
            el.className = 'pw-hover-scrub-marker';
            el.style.width = '16px';
            el.style.height = '16px';
            el.style.borderRadius = '50%';
            el.style.backgroundColor = '#0284C7';
            el.style.border = '2.5px solid #FFFFFF';
            el.style.boxShadow = '0 0 0 3px rgba(2, 132, 199, 0.45), 0 2px 8px rgba(0, 0, 0, 0.6)';
            el.style.pointerEvents = 'none';
            hoverScrubMarker = new maplibregl.Marker({ element: el })
                .setLngLat([lon, lat])
                .addTo(map);
        } else {
            hoverScrubMarker.setLngLat([lon, lat]);
        }
    }

    function clearHoverScrubPoint() {
        if (hoverScrubMarker) {
            hoverScrubMarker.remove();
            hoverScrubMarker = null;
        }
    }

    function showProfilePosition(lat, lon, zoomIfNeeded) {
        if (!map) return;
        setHoverScrubPoint(lat, lon);

        if (zoomIfNeeded) {
            ensurePointVisible(lat, lon, 14);
        }
    }

    function ensurePointVisible(lat, lon, minZoom) {
        if (!map) return;
        minZoom = minZoom || 14;
        const curZoom = map.getZoom();
        const canvas = map.getCanvas();
        const pt = map.project([lon, lat]);
        const pad = 40;
        const w = canvas.width / (window.devicePixelRatio || 1);
        const h = canvas.height / (window.devicePixelRatio || 1);
        const isVisible = (pt.x >= pad && pt.x <= (w - pad) && pt.y >= pad && pt.y <= (h - pad));

        if (!isVisible || curZoom < minZoom) {
            const targetZoom = curZoom < minZoom ? minZoom : curZoom;
            map.flyTo({
                center: [lon, lat],
                zoom: targetZoom,
                duration: 700,
                essential: true
            });
        }
    }

    function centerOnPoint(lon, lat) {
        if (!map) return;
        map.flyTo({
            center: [lon, lat],
            duration: 600,
            essential: true
        });
    }

    function zoomTo(minLon, minLat, maxLon, maxLat, padding) {
        if (!map) return;
        map.fitBounds([[minLon, minLat], [maxLon, maxLat]], {
            padding: padding || 50,
            maxZoom: 17,
            duration: 1000
        });
    }

    function setBaseLayer(layerName, styleUrl, pmtilesUrl) {
        if (!map) return;
        currentBaseLayer = (layerName || 'topo').toLowerCase();

        // 1. Hide all base raster layers
        BASE_RASTER_LAYERS.forEach(id => {
            if (map.getLayer(id)) {
                map.setLayoutProperty(id, 'visibility', 'none');
            }
        });

        // 2. Hide/show PMTiles layers
        const isPmTilesMode = (currentBaseLayer === 'pmtiles');
        activePmTileLayerIds.forEach(id => {
            if (map.getLayer(id)) {
                map.setLayoutProperty(id, 'visibility', isPmTilesMode ? 'visible' : 'none');
            }
        });

        // 3. Turn on the selected base raster layer
        if (currentBaseLayer === 'topo') {
            if (map.getLayer('topo-layer')) map.setLayoutProperty('topo-layer', 'visibility', 'visible');
        } else if (currentBaseLayer === 'osm' || currentBaseLayer === 'streets') {
            if (map.getLayer('osm-layer')) map.setLayoutProperty('osm-layer', 'visibility', 'visible');
        } else if (currentBaseLayer === 'satellite') {
            if (map.getLayer('satellite-layer')) map.setLayoutProperty('satellite-layer', 'visibility', 'visible');
        } else if (currentBaseLayer === 'hybrid') {
            if (map.getLayer('satellite-layer')) map.setLayoutProperty('satellite-layer', 'visibility', 'visible');
            if (map.getLayer('hybrid-reference-layer')) map.setLayoutProperty('hybrid-reference-layer', 'visibility', 'visible');
        } else if (currentBaseLayer === 'quads') {
            if (map.getLayer('quads-layer')) map.setLayoutProperty('quads-layer', 'visibility', 'visible');
        } else if (currentBaseLayer === 'opentopo') {
            if (map.getLayer('opentopo-layer')) map.setLayoutProperty('opentopo-layer', 'visibility', 'visible');
        } else if (isPmTilesMode) {
            if (pendingPmTilesConfig && activePmTileLayerIds.length === 0) {
                setPmTilesLayers(pendingPmTilesConfig);
            }
        }
        ensureOverlayLayerPositions();
        updateEditGeoJson();
    }

    function setPadUsVisible(visible) {
        if (!map) return;
        if (map.getLayer('padus-layer')) {
            map.setLayoutProperty('padus-layer', 'visibility', visible ? 'visible' : 'none');
        }
    }

    function set3dTerrain(enabled, exaggeration) {
        if (!map) return;
        // 3D DEM mesh is always considered true per requirement
        if (activeTerrainSourceId && map.getSource(activeTerrainSourceId)) {
            try {
                map.setTerrain({ source: activeTerrainSourceId, exaggeration: exaggeration || 1.25 });
            } catch (e) {
                console.warn('[MapEditor] Error setting terrain:', e);
            }
        }
    }

    function getPmTilesAnchorLayer() {
        if (!map) return undefined;
        if (map.getLayer('padus-layer')) return 'padus-layer';
        if (map.getLayer('pw-tracks-casing')) return 'pw-tracks-casing';
        return undefined;
    }

    async function setPmTilesLayers(config) {
        const mySeq = ++pmTilesApplySeq;

        if (!config && window._lastPmTilesConfig) {
            config = window._lastPmTilesConfig;
        }
        if (!config) return;
        pendingPmTilesConfig = config;

        if (!map || !isInitialized) {
            return;
        }

        let layers = [];
        let styleJson = null;
        let styleFileName = null;
        let styleUrl = null;
        let tileServerBase = 'http://127.0.0.1:18234/';

        if (Array.isArray(config)) {
            layers = config;
        } else if (typeof config === 'object') {
            layers = config.layers || [];
            styleJson = config.styleJson || null;
            styleFileName = config.styleFileName || null;
            styleUrl = config.styleUrl || null;
            tileServerBase = config.tileServerBase || tileServerBase;
        }

        // Preserve explicit UI Order (0 = top of list = foreground/topmost, higher order = bottom/background)
        const enabledLayers = layers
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

        let styleObj = null;
        if (styleFileName || styleJson) {
            if (styleJson && typeof styleJson === 'string' && styleJson.trim().length > 0) {
                try { styleObj = JSON.parse(styleJson); } catch (e) { }
            }
            if (!styleObj && styleUrl) {
                try {
                    const resp = await fetch(styleUrl);
                    if (mySeq !== pmTilesApplySeq) return;
                    if (resp.ok) {
                        const text = await resp.text();
                        if (mySeq !== pmTilesApplySeq) return;
                        if (text && text.trim().length > 0) styleObj = JSON.parse(text);
                    }
                } catch (e) { }
            }
        }

        if (mySeq !== pmTilesApplySeq || !map || !isInitialized) return;

        // Pre-inspect PMTiles headers so vector style sources NEVER hijack raster archives (e.g. fstopo_az_tucson.pmtiles)
        const layerMetaByFile = new Map();
        if (typeof pmtiles !== 'undefined' && pmtiles.PMTiles) {
            await Promise.all(enabledLayers.map(async (l) => {
                try {
                    const p = new pmtiles.PMTiles(l.url);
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

        if (mySeq !== pmTilesApplySeq || !map || !isInitialized) return;

        const isVectorFile = (l) => !layerMetaByFile.has(l.fileName) || layerMetaByFile.get(l.fileName).isVector;
        const isRasterFile = (l) => !layerMetaByFile.has(l.fileName) || !layerMetaByFile.get(l.fileName).isVector;
        const matchesSourceType = (sType, l) => (sType === 'vector') ? isVectorFile(l) : isRasterFile(l);

        const consumedFileNames = new Set();
        const preparedSources = [];
        const preparedLayers = [];
        let preparedTerrainSourceId = null;
        let styleTerrainDef = null;

        if (styleObj && styleObj.layers && styleObj.layers.length > 0) {
            const sourceMatchedLayer = {};
            const sourceVectorLayers = {};

            const sources = styleObj.sources || {};
            for (const [sId, srcDef] of Object.entries(sources)) {
                try {
                    const sCopy = JSON.parse(JSON.stringify(srcDef));
                    let resolvedUrl = null;
                    let matchedLayer = null;

                    // 1. Direct match with enabled PMTiles file (respecting vector vs raster tileType)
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

                    // 2. Semantic role matching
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

                    // 3. Fallback by raw type (do not hijack unrelated historic/vector files)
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

                    if (!resolvedUrl) {
                        // Source has no matching enabled PMTiles file; skip to prevent 404s
                        continue;
                    }

                    sourceMatchedLayer[sId] = matchedLayer;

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

                    sCopy.url = resolvedUrl;
                    delete sCopy.tiles;

                    if (sCopy.type === 'raster' && !sCopy.tileSize) sCopy.tileSize = 256;
                    if (sCopy.type === 'raster-dem') {
                        if (!sCopy.tileSize) sCopy.tileSize = 256;
                        if (!sCopy.encoding) sCopy.encoding = 'mapbox';
                        preparedTerrainSourceId = sId;
                    }

                    preparedSources.push({ id: sId, def: sCopy });
                } catch (e) {
                    console.warn('[MapEditor] Error preparing PMTiles source:', sId, e);
                }
            }

            const preparedSourceIds = new Set(preparedSources.map(s => s.id));
            const isPmTilesMode = (currentBaseLayer === 'pmtiles');
            const validTypes = ['fill', 'line', 'symbol', 'circle', 'heatmap', 'fill-extrusion', 'raster', 'hillshade', 'background'];

            for (const lDef of styleObj.layers) {
                if (!lDef || !lDef.id) continue;
                try {
                    const lCopy = JSON.parse(JSON.stringify(lDef));
                    lCopy.layout = lCopy.layout || {};
                    lCopy.layout.visibility = isPmTilesMode ? 'visible' : 'none';

                    if (lCopy.type === 'sky') {
                        preparedLayers.push({ id: lCopy.id, isSky: true, def: lCopy, order: Number.MAX_SAFE_INTEGER, subIndex: preparedLayers.length });
                        continue;
                    }

                    if (!validTypes.includes(lCopy.type)) continue;
                    if (lCopy.type !== 'background' && (!lCopy.source || !preparedSourceIds.has(lCopy.source))) continue;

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

                    if (lCopy.paint && lCopy.paint['raster-blend-mode']) delete lCopy.paint['raster-blend-mode'];
                    if (Array.isArray(lCopy.filter) && lCopy.filter[0] === '') lCopy.filter[0] = '==';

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
                } catch (e) {
                    console.warn('[MapEditor] Error preparing PMTiles layer:', lDef.id, e);
                }
            }

            if (styleObj.terrain && styleObj.terrain.source && preparedSourceIds.has(styleObj.terrain.source)) {
                styleTerrainDef = {
                    source: styleObj.terrain.source,
                    exaggeration: styleObj.terrain.exaggeration != null ? styleObj.terrain.exaggeration : 1.25
                };
            }
        }

        // Collect any remaining enabled PMTiles layers not consumed by the style (e.g. historic raster PMTiles)
        const unconsumedLayers = enabledLayers.filter(l => !consumedFileNames.has(l.fileName));
        const isPmTilesVisible = (currentBaseLayer === 'pmtiles');

        for (let i = 0; i < unconsumedLayers.length; i++) {
            const l = unconsumedLayers[i];
            const sourceId = `pw-pmtiles-source-${i}`;
            const layerId = `pw-pmtiles-layer-${i}`;
            const layerOrder = layerOrderMap.has(l.fileName) ? layerOrderMap.get(l.fileName) : (enabledLayers.length + i);

            try {
                if (typeof pmtiles === 'undefined' || !pmtiles.PMTiles) continue;
                const info = layerMetaByFile.get(l.fileName);
                const header = info && info.header ? info.header : await new pmtiles.PMTiles(l.url).getHeader();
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
                        try { meta = await new pmtiles.PMTiles(l.url).getMetadata(); } catch (e) { }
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

                    if (vectorLayerNames.length === 0) {
                        const stem = (l.fileName || '').replace(/\.pmtiles$/i, '');
                        if (meta && meta.name) vectorLayerNames.push(meta.name);
                        if (stem && !vectorLayerNames.includes(stem)) vectorLayerNames.push(stem);
                        if (stem.includes('contour')) {
                            ['az_contours', 'contours', 'contour'].forEach(c => {
                                if (!vectorLayerNames.includes(c)) vectorLayerNames.push(c);
                            });
                        }
                        if (vectorLayerNames.length === 0) vectorLayerNames.push('default');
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
                                    visibility: isPmTilesVisible ? 'visible' : 'none'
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
                                        visibility: isPmTilesVisible ? 'visible' : 'none'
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
                                    visibility: isPmTilesVisible ? 'visible' : 'none'
                                }
                            }
                        });
                    }
                }
            } catch (err) {
                console.warn(`[MapEditor] Skipping PMTiles layer "${l.fileName}":`, err.message || err);
            }
        }

        if (mySeq !== pmTilesApplySeq || !map || !isInitialized) return;

        clearPmTilesLayers();

        const anchorLayer = getPmTilesAnchorLayer();

        if (styleObj && styleObj.layers && styleObj.layers.length > 0) {
            registerCustomMapIcons(map);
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
            if (styleObj.sky && typeof map.setSky === 'function') {
                try {
                    map.setSky(styleObj.sky);
                } catch (e) { }
            }
        }

        for (const s of preparedSources) {
            try {
                if (!map.getSource(s.id)) {
                    map.addSource(s.id, s.def);
                    activePmTileSourceIds.push(s.id);
                }
            } catch (e) {
                console.warn('[MapEditor] Error adding PMTiles source:', s.id, e);
            }
        }

        // Sort bottom-to-top so higher UI Order adds first (underneath), and lower UI Order (0 = top) adds last (on top)
        preparedLayers.sort((a, b) => {
            if (b.order !== a.order) return b.order - a.order;
            return a.subIndex - b.subIndex;
        });

        for (const item of preparedLayers) {
            if (item.isSky) {
                if (typeof map.setSky === 'function') {
                    try { map.setSky(item.def.paint || {}); } catch (e) { }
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
                if (map.getLayer(item.id)) map.removeLayer(item.id);
                map.addLayer(item.def, anchorLayer);
                activePmTileLayerIds.push(item.id);
            } catch (e) {
                console.warn('[MapEditor] Error adding PMTiles layer:', item.id, e);
            }
        }

        if (styleTerrainDef && map.getSource(styleTerrainDef.source)) {
            activeTerrainSourceId = styleTerrainDef.source;
            try { map.setTerrain(styleTerrainDef); } catch (e) { }
        } else if (preparedTerrainSourceId && map.getSource(preparedTerrainSourceId)) {
            activeTerrainSourceId = preparedTerrainSourceId;
            try { map.setTerrain({ source: preparedTerrainSourceId, exaggeration: 1.25 }); } catch (e) { }
        }

        ensureOverlayLayerPositions();
        updateEditGeoJson();
    }

    function clearPmTilesLayers() {
        if (!map) return;
        activePmTileLayerIds.forEach(id => {
            if (map.getLayer(id)) {
                try { map.removeLayer(id); } catch (e) { }
            }
        });
        activePmTileLayerIds = [];

        if (typeof map.getTerrain === 'function' && map.getTerrain()) {
            const terrainSrc = map.getTerrain().source;
            if (terrainSrc && activePmTileSourceIds.includes(terrainSrc)) {
                try { map.setTerrain(null); } catch (e) { }
            }
        }
        activeTerrainSourceId = null;

        activePmTileSourceIds.forEach(id => {
            if (map.getSource(id)) {
                try { map.removeSource(id); } catch (e) { }
            }
        });
        activePmTileSourceIds = [];
    }

    function resize() {
        if (map) {
            map.resize();
        }
    }

    window.PointedWaymarksMap = {
        init,
        setMapData,
        setTrackEditingMode,
        setSelectedTrackPoints,
        deleteSelectedTrackPoints,
        setBoxSelectMode,
        setAddWaypointMode,
        setHoverScrubPoint,
        clearHoverScrubPoint,
        showProfilePosition,
        ensurePointVisible,
        centerOnPoint,
        zoomTo,
        setBaseLayer,
        setPadUsVisible,
        set3dTerrain,
        setPmTilesLayers,
        resize,
        setMapTilerApiKey,
        setWeatherOverlayVisible,
        getWeatherOverlayVisible,
        turnOffAllWeatherOverlays
    };
})();
