using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using PwMapLayers.Models;
using Spectre.Console;

namespace PwMapLayers.Services;

public record MapPickerResult(BoundingBox BBox, List<string> SelectedQuadIds);

public class MapPickerService
{
    public static async Task<BoundingBox?> PickBoundingBoxAsync(
        string title,
        string instruction,
        BoundingBox? initialBox = null,
        bool isFsTopoMode = false,
        CancellationToken ct = default,
        double? maxAreaSqDeg = null,
        bool isUsgsQuadMode = false,
        bool isDemHgtMode = false)
    {
        var res = await PickAreaAsync(title, instruction, initialBox, isFsTopoMode, ct, maxAreaSqDeg, isUsgsQuadMode, isDemHgtMode);
        return res?.BBox;
    }

    public static async Task<MapPickerResult?> PickAreaAsync(
        string title,
        string instruction,
        BoundingBox? initialBox = null,
        bool isFsTopoMode = false,
        CancellationToken ct = default,
        double? maxAreaSqDeg = null,
        bool isUsgsQuadMode = false,
        bool isDemHgtMode = false)
    {
        int port = GetAvailablePort();
        string prefix = $"http://127.0.0.1:{port}/";

        var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        var tcs = new TaskCompletionSource<MapPickerResult?>(TaskCreationOptions.RunContinuationsAsynchronously);

        var initBbox = initialBox ?? (isUsgsQuadMode
            ? new BoundingBox(-111.0, 32.125, -110.5, 32.625)
            : isDemHgtMode
                ? new BoundingBox(-112.0, 31.5, -109.5, 34.0)
                : new BoundingBox(-111.2, 32.1, -110.5, 32.7)); // Coronado / Mount Lemmon region

        string fstopoJson = isFsTopoMode ? FsTopoService.GetQuadsJson() : "[]";
        string html = GenerateMapHtml(title, instruction, initBbox, isFsTopoMode, fstopoJson, maxAreaSqDeg, isUsgsQuadMode, isDemHgtMode);

        _ = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                try
                {
                    var ctx = await listener.GetContextAsync();
                    var req = ctx.Request;
                    var resp = ctx.Response;

                    if (req.HttpMethod == "GET" && (req.Url?.AbsolutePath == "/" || req.Url?.AbsolutePath == "/index.html"))
                    {
                        byte[] buffer = Encoding.UTF8.GetBytes(html);
                        resp.ContentType = "text/html; charset=utf-8";
                        resp.ContentLength64 = buffer.Length;
                        await resp.OutputStream.WriteAsync(buffer, ct);
                        resp.OutputStream.Close();
                    }
                    else if (req.HttpMethod == "POST" && req.Url?.AbsolutePath == "/submit")
                    {
                        using var reader = new StreamReader(req.InputStream, req.ContentEncoding);
                        string body = await reader.ReadToEndAsync(ct);
                        using var doc = JsonDocument.Parse(body);
                        var root = doc.RootElement;

                        double minLon = root.GetProperty("minLon").GetDouble();
                        double minLat = root.GetProperty("minLat").GetDouble();
                        double maxLon = root.GetProperty("maxLon").GetDouble();
                        double maxLat = root.GetProperty("maxLat").GetDouble();
                        var pickedBox = new BoundingBox(minLon, minLat, maxLon, maxLat);

                        if (maxAreaSqDeg.HasValue && pickedBox.AreaSqDeg > maxAreaSqDeg.Value + 1e-6)
                        {
                            byte[] errBuf = Encoding.UTF8.GetBytes($"{{\"status\":\"error\",\"message\":\"Selection area ({pickedBox.AreaSqDeg:F2} sq deg) exceeds max allowed ({maxAreaSqDeg.Value:F2} sq deg).\"}}");
                            resp.StatusCode = 400;
                            resp.ContentType = "application/json";
                            resp.ContentLength64 = errBuf.Length;
                            await resp.OutputStream.WriteAsync(errBuf, ct);
                            resp.OutputStream.Close();
                            continue;
                        }

                        var quadIds = new List<string>();
                        if (root.TryGetProperty("selectedQuadIds", out var qArray))
                        {
                            foreach (var q in qArray.EnumerateArray())
                            {
                                var id = q.GetString();
                                if (!string.IsNullOrEmpty(id)) quadIds.Add(id);
                            }
                        }

                        byte[] buffer = Encoding.UTF8.GetBytes("{\"status\":\"ok\"}");
                        resp.ContentType = "application/json";
                        resp.ContentLength64 = buffer.Length;
                        await resp.OutputStream.WriteAsync(buffer, ct);
                        resp.OutputStream.Close();

                        tcs.TrySetResult(new MapPickerResult(pickedBox, quadIds));
                        break;
                    }
                    else if (req.HttpMethod == "POST" && req.Url?.AbsolutePath == "/cancel")
                    {
                        byte[] buffer = Encoding.UTF8.GetBytes("{\"status\":\"cancelled\"}");
                        resp.ContentType = "application/json";
                        resp.ContentLength64 = buffer.Length;
                        await resp.OutputStream.WriteAsync(buffer, ct);
                        resp.OutputStream.Close();

                        tcs.TrySetResult(null);
                        break;
                    }
                    else
                    {
                        resp.StatusCode = 404;
                        resp.Close();
                    }
                }
                catch
                {
                    break;
                }
            }
        }, ct);

        AnsiConsole.MarkupLine($"[cyan]Opening interactive map selector at [bold yellow]{prefix}[/] in your web browser...[/]");
        AnsiConsole.MarkupLine("[grey]Drag the rectangle on the map to choose your area, then click 'Confirm Selection'.[/]");

        try
        {
            Process.Start(new ProcessStartInfo(prefix) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[yellow]Could not launch browser automatically ({Markup.Escape(ex.Message)}). Please open this link in your browser:[/] [bold]{prefix}[/]");
        }

        using var reg = ct.Register(() => tcs.TrySetCanceled());

        MapPickerResult? result = null;
        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Aesthetic)
            .StartAsync("Waiting for area selection in web browser (or press Ctrl+C to cancel)...", async _ =>
            {
                result = await tcs.Task;
            });

        try { listener.Stop(); } catch { }

        return result;
    }

    private static int GetAvailablePort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private static string GenerateMapHtml(string title, string instruction, BoundingBox init, bool isFsTopo, string fstopoJson, double? maxAreaSqDeg = null, bool isUsgsQuad = false, bool isDemHgt = false)
    {
        string confirmBtnText = isFsTopo
            ? "✓ Confirm Selection &amp; Generate Mosaic PMTiles"
            : isUsgsQuad
                ? "✓ Confirm Area &amp; Query USGS Topo API"
                : isDemHgt
                    ? "✓ Confirm Area &amp; Choose Destination Folder"
                    : "✓ Confirm Selection &amp; Return to Console";
        string maxAreaJs = maxAreaSqDeg.HasValue
            ? maxAreaSqDeg.Value.ToString("G", System.Globalization.CultureInfo.InvariantCulture)
            : "null";
        string dblClickInstruction = (isFsTopo || isUsgsQuad || isDemHgt)
            ? "Double-click anywhere on the map to center the selection rectangle."
            : "";
        string extraInstruction = isFsTopo
            ? " Hold <b>Ctrl</b> and click any quad boundary to toggle its selection."
            : (maxAreaSqDeg.HasValue ? $" Max area: <b>{maxAreaSqDeg.Value:F2} sq deg</b>." : "");
        string presetButtons = isDemHgt
            ? "<button class=\"btn-tool\" onclick=\"setBounds(31.0, -115.0, 37.0, -109.0)\">Arizona</button>\n      <button class=\"btn-tool\" onclick=\"setBounds(37.0, -109.0, 41.0, -102.0)\">Colorado</button>\n      <button class=\"btn-tool\" onclick=\"setBounds(45.5, -124.5, 49.0, -117.0)\">Washington</button>\n      <button class=\"btn-tool\" onclick=\"setBounds(42.5, -73.0, 45.5, -70.0)\">NH / VT / ME</button>\n      <button class=\"btn-tool\" onclick=\"setBounds(59.5, -152.0, 64.0, -145.0)\">Alaska Central</button>"
            : (maxAreaSqDeg.HasValue && maxAreaSqDeg.Value < 2.0)
                ? "<button class=\"btn-tool\" onclick=\"resetToCoronado()\">Coronado / Tucson</button>\n      <button class=\"btn-tool\" onclick=\"resetToSedona()\">Sedona / Oak Creek</button>\n      <button class=\"btn-tool\" onclick=\"resetToYosemite()\">Yosemite Valley</button>"
                : "<button class=\"btn-tool\" onclick=\"resetToCoronado()\">Coronado / Tucson</button>\n      <button class=\"btn-tool\" onclick=\"resetToFourCorners()\">Four Corners</button>\n      <button class=\"btn-tool\" onclick=\"resetToSierra()\">Sierra Nevada</button>";

        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <title>{{title}}</title>
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <link rel="stylesheet" href="https://unpkg.com/leaflet@1.9.4/dist/leaflet.css" />
  <style>
    * { box-sizing: border-box; margin: 0; padding: 0; }
    html, body { width: 100%; height: 100%; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, Helvetica, Arial, sans-serif; overflow: hidden; }
    #map { width: 100%; height: 100%; }
    .panel {
      position: absolute; top: 14px; left: 60px; right: 14px; max-width: 900px;
      background: rgba(28, 33, 40, 0.95); backdrop-filter: blur(8px);
      border: 1px solid #444c56; border-radius: 8px; padding: 12px 18px;
      color: #adbac7; z-index: 1000; box-shadow: 0 8px 24px rgba(0,0,0,0.5);
    }
    .panel h2 { font-size: 16px; color: #539bf5; margin-bottom: 4px; display: flex; align-items: center; justify-content: space-between; }
    .panel p { font-size: 13px; color: #768390; margin-bottom: 8px; }
    .stats-bar {
      display: flex; gap: 16px; font-family: ui-monospace, SFMono-Regular, "SF Mono", Menlo, Consolas, monospace;
      font-size: 12px; background: #22272e; padding: 6px 12px; border-radius: 6px; border: 1px solid #373e47;
      margin-bottom: 10px; flex-wrap: wrap; align-items: center;
    }
    .stats-item span { color: #539bf5; font-weight: bold; }
    .stats-item span.highlight { color: #57ab5a; }
    .btn-row { display: flex; gap: 10px; align-items: center; justify-content: flex-end; flex-wrap: wrap; }
    button {
      padding: 8px 16px; font-size: 13px; font-weight: 600; border-radius: 6px; cursor: pointer; border: 1px solid transparent; transition: all 0.15s ease;
    }
    button:disabled { opacity: 0.45; cursor: not-allowed !important; }
    .btn-confirm { background: #238636; color: #ffffff; border-color: #2ea043; }
    .btn-confirm:hover:not(:disabled) { background: #2ea043; }
    .stats-item span.warn { color: #f85149; }
    .btn-cancel { background: #373e47; color: #adbac7; border-color: #444c56; }
    .btn-cancel:hover { background: #444c56; }
    .btn-tool { background: #2d333b; color: #539bf5; border-color: #444c56; font-size: 12px; padding: 5px 10px; }
    .btn-tool:hover { background: #373e47; }
    .btn-tool-active { background: #1f6feb !important; color: #ffffff !important; border-color: #388bfd !important; }
    #successModal {
      display: none; position: fixed; inset: 0; background: rgba(0,0,0,0.85); z-index: 2000;
      align-items: center; justify-content: center; text-align: center; color: #adbac7;
    }
    #successModal h1 { font-size: 28px; color: #57ab5a; margin-bottom: 12px; }
    .leaflet-tooltip { background: #1c2128; color: #adbac7; border: 1px solid #444c56; border-radius: 4px; font-size: 12px; pointer-events: none; }
    body.ctrl-pressed #map { cursor: crosshair !important; }
  </style>
</head>
<body>
  <div class="panel">
    <h2>
      <span>{{title}}</span>
      <span style="font-size: 12px; color: #768390;">PwMapLayers</span>
    </h2>
    <p>{{instruction}} Drag the rectangle or adjust its corners. {{dblClickInstruction}}{{extraInstruction}}</p>
    <div class="stats-bar">
      <div class="stats-item">West: <span id="valWest">{{init.MinLon:F4}}</span></div>
      <div class="stats-item">South: <span id="valSouth">{{init.MinLat:F4}}</span></div>
      <div class="stats-item">East: <span id="valEast">{{init.MaxLon:F4}}</span></div>
      <div class="stats-item">North: <span id="valNorth">{{init.MaxLat:F4}}</span></div>
      <div class="stats-item">Size: <span id="valSize">--</span></div>
      <div class="stats-item">Area: <span id="valArea">--</span></div>
      {{(isUsgsQuad ? "<div class=\"stats-item\">Approx 7.5' Quads: <span id=\"valUsgsQuads\" class=\"highlight\">--</span></div>" : "")}}
      {{(isDemHgt ? "<div class=\"stats-item\">1°×1° .hgt Tiles: <span id=\"valDemTiles\" class=\"highlight\">--</span></div>" : "")}}
      {{(isFsTopo ? "<div class=\"stats-item\">FSTopo Quads Selected: <span id=\"valQuads\" class=\"highlight\">0 quads</span></div>" : "")}}
    </div>
    <div class="btn-row">
      {{(isFsTopo ? "<button class=\"btn-tool\" id=\"btnClearOverrides\" onclick=\"clearOverrides()\" style=\"display:none; color: #f85149;\">Clear Overrides</button>" : "")}}
      {{(isFsTopo ? "<button class=\"btn-tool\" id=\"btnMode\" onclick=\"toggleClickMode()\" title=\"Toggle whether clicks require holding the Control key\">Mode: Ctrl+Click</button>" : "")}}
      {{presetButtons}}
      <button class="btn-cancel" onclick="cancelSelection()">Cancel</button>
      <button class="btn-confirm" id="btnConfirm" onclick="confirmSelection()">{{confirmBtnText}}</button>
    </div>
  </div>

  <div id="map"></div>

  <div id="successModal">
    <div>
      <h1>✓ Selection Confirmed</h1>
      <p style="font-size: 16px; margin-bottom: 8px;">Selection sent to PwMapLayers console.</p>
      <p style="color: #768390; font-size: 14px;">You can now close this browser tab and return to your terminal.</p>
    </div>
  </div>

  <script src="https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"></script>
  <script>
    const isFsTopo = {{isFsTopo.ToString().ToLowerInvariant()}};
    const isUsgsQuad = {{isUsgsQuad.ToString().ToLowerInvariant()}};
    const isDemHgt = {{isDemHgt.ToString().ToLowerInvariant()}};
    const maxAreaSqDeg = {{maxAreaJs}};
    const rawFstopoQuads = {{fstopoJson}};

    const osm = L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      attribution: '© OpenStreetMap contributors'
    });

    const topo = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Topo_Map/MapServer/tile/{z}/{y}/{x}', {
      maxZoom: 18,
      attribution: 'Esri, USGS, NOAA'
    });

    const sat = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', {
      maxZoom: 18,
      attribution: 'Esri, Maxar'
    });

    const map = L.map('map', {
      center: isDemHgt ? [39.5, -98.5] : [{{(init.MinLat + init.MaxLat)/2.0}}, {{(init.MinLon + init.MaxLon)/2.0}}],
      zoom: isDemHgt ? 4 : (isUsgsQuad ? 9 : 8),
      doubleClickZoom: !(isFsTopo || isUsgsQuad || isDemHgt),
      layers: [topo]
    });

    const layerControl = L.control.layers({
      "Esri Topo": topo,
      "OpenStreetMap": osm,
      "Satellite Imagery": sat
    }).addTo(map);

    // Initial rectangle bounds
    let s = {{init.MinLat}};
    let w = {{init.MinLon}};
    let n = {{init.MaxLat}};
    let e = {{init.MaxLon}};

    let rect = L.rectangle([[s, w], [n, e]], {
      color: '#539bf5',
      weight: 2,
      fillColor: '#539bf5',
      fillOpacity: 0.15,
      interactive: false
    }).addTo(map);

    let markerNW = L.marker([n, w], { draggable: true }).addTo(map);
    let markerSE = L.marker([s, e], { draggable: true }).addTo(map);

    let manualIncluded = new Set();
    let manualExcluded = new Set();
    let directClickMode = false;

    window.addEventListener('keydown', function(e) {
      if (e.key === 'Control' || e.key === 'Meta') {
        document.body.classList.add('ctrl-pressed');
      }
    });

    window.addEventListener('keyup', function(e) {
      if (e.key === 'Control' || e.key === 'Meta') {
        document.body.classList.remove('ctrl-pressed');
      }
    });

    // Setup FSTopo Quad footprints layer
    let fstopoQuadItems = [];
    if (isFsTopo && rawFstopoQuads && rawFstopoQuads.length > 0) {
      const canvasRenderer = L.canvas({ padding: 0.5 });
      const fstopoGroup = L.layerGroup().addTo(map);
      layerControl.addOverlay(fstopoGroup, "FSTopo Quad Boundaries");

      rawFstopoQuads.forEach(q => {
        const qRect = L.rectangle([[q.s, q.w], [q.n, q.e]], {
          renderer: canvasRenderer,
          color: '#e67e22',
          weight: 1,
          fillColor: '#f39c12',
          fillOpacity: 0.08
        });
        qRect.bindTooltip(`<b>${q.name}</b><br>Block: ${q.block}`, { sticky: true });

        qRect.on('click', function(e) {
          if (directClickMode || e.originalEvent.ctrlKey || e.originalEvent.metaKey) {
            L.DomEvent.stopPropagation(e);
            L.DomEvent.preventDefault(e);
            toggleQuadSelection(q.id);
          }
        });

        qRect.addTo(fstopoGroup);
        fstopoQuadItems.push({ data: q, layer: qRect });
      });
    }

    function isQuadSelected(q) {
      if (manualExcluded.has(q.id)) return false;
      if (manualIncluded.has(q.id)) return true;
      return !(q.n <= s || q.s >= n || q.e <= w || q.w >= e);
    }

    function toggleQuadSelection(qId) {
      const qItem = fstopoQuadItems.find(it => it.data.id === qId);
      if (!qItem) return;
      const q = qItem.data;
      const currentlySelected = isQuadSelected(q);
      const inRect = !(q.n <= s || q.s >= n || q.e <= w || q.w >= e);

      if (currentlySelected) {
        manualIncluded.delete(q.id);
        if (inRect) {
          manualExcluded.add(q.id);
        }
      } else {
        manualExcluded.delete(q.id);
        if (!inRect) {
          manualIncluded.add(q.id);
        }
      }

      updateStats();
    }

    function toggleClickMode() {
      directClickMode = !directClickMode;
      const btn = document.getElementById('btnMode');
      if (btn) {
        btn.textContent = directClickMode ? "Mode: Direct Click (Active)" : "Mode: Ctrl+Click";
        if (directClickMode) {
          btn.classList.add('btn-tool-active');
        } else {
          btn.classList.remove('btn-tool-active');
        }
      }
    }

    function clearOverrides() {
      manualIncluded.clear();
      manualExcluded.clear();
      updateStats();
    }

    function updateFromMarkers() {
      const posNW = markerNW.getLatLng();
      const posSE = markerSE.getLatLng();

      n = Math.max(posNW.lat, posSE.lat);
      s = Math.min(posNW.lat, posSE.lat);
      e = Math.max(posNW.lng, posSE.lng);
      w = Math.min(posNW.lng, posSE.lng);

      rect.setBounds([[s, w], [n, e]]);
      updateStats();
    }

    markerNW.on('drag', updateFromMarkers);
    markerSE.on('drag', updateFromMarkers);

    function centerRectAt(latlng) {
      const halfLat = Math.abs(n - s) / 2.0;
      const halfLon = Math.abs(e - w) / 2.0;
      const clampedLat = halfLat < 85
        ? Math.max(-85 + halfLat, Math.min(85 - halfLat, latlng.lat))
        : latlng.lat;

      s = clampedLat - halfLat;
      n = clampedLat + halfLat;
      w = latlng.lng - halfLon;
      e = latlng.lng + halfLon;

      markerNW.setLatLng([n, w]);
      markerSE.setLatLng([s, e]);
      rect.setBounds([[s, w], [n, e]]);
      updateStats();
    }

    if (isFsTopo || isUsgsQuad || isDemHgt) {
      map.on('dblclick', function(ev) {
        if (ev.originalEvent && (ev.originalEvent.ctrlKey || ev.originalEvent.metaKey)) {
          return;
        }
        centerRectAt(ev.latlng);
      });
    }

    // Draw reference 1-degree DEM tile boundaries when in US .hgt Download mode
    if (isDemHgt) {
      const demGridGroup = L.layerGroup().addTo(map);
      layerControl.addOverlay(demGridGroup, "1°×1° DEM Grid (.hgt)");
      function updateDemGrid() {
        demGridGroup.clearLayers();
        if (map.getZoom() < 4) return;
        const b = map.getBounds();
        const minLat = Math.max(-85, Math.floor(b.getSouth()));
        const maxLat = Math.min(85, Math.ceil(b.getNorth()));
        const minLon = Math.max(-180, Math.floor(b.getWest()));
        const maxLon = Math.min(180, Math.ceil(b.getEast()));
        if ((maxLat - minLat) > 65 || (maxLon - minLon) > 95) return;

        for (let lat = minLat; lat <= maxLat; lat += 1) {
          L.polyline([[lat, minLon], [lat, maxLon]], { color: '#e67e22', weight: 1, opacity: 0.45, interactive: false }).addTo(demGridGroup);
        }
        for (let lon = minLon; lon <= maxLon; lon += 1) {
          L.polyline([[minLat, lon], [maxLat, lon]], { color: '#e67e22', weight: 1, opacity: 0.45, interactive: false }).addTo(demGridGroup);
        }
      }
      map.on('moveend zoomend', updateDemGrid);
      updateDemGrid();
    }

    // Draw reference 7.5-minute (0.125 deg) quad boundaries when in USGS 1:24k Quad mode
    if (isUsgsQuad) {
      const quadGridGroup = L.layerGroup().addTo(map);
      layerControl.addOverlay(quadGridGroup, "7.5' Quad Grid (1:24,000)");
      function updateQuadGrid() {
        quadGridGroup.clearLayers();
        if (map.getZoom() < 8) return;
        const b = map.getBounds();
        const step = 0.125;
        const minLat = Math.max(15, Math.floor(b.getSouth() / step) * step);
        const maxLat = Math.min(72, Math.ceil(b.getNorth() / step) * step);
        const minLon = Math.max(-180, Math.floor(b.getWest() / step) * step);
        const maxLon = Math.min(180, Math.ceil(b.getEast() / step) * step);
        if ((maxLat - minLat) / step > 45 || (maxLon - minLon) / step > 45) return;

        for (let lat = minLat; lat <= maxLat + 1e-6; lat += step) {
          L.polyline([[lat, minLon], [lat, maxLon]], { color: '#e67e22', weight: 1, opacity: 0.45, interactive: false }).addTo(quadGridGroup);
        }
        for (let lon = minLon; lon <= maxLon + 1e-6; lon += step) {
          L.polyline([[minLat, lon], [maxLat, lon]], { color: '#e67e22', weight: 1, opacity: 0.45, interactive: false }).addTo(quadGridGroup);
        }
      }
      map.on('moveend zoomend', updateQuadGrid);
      updateQuadGrid();
    }

    function setBounds(newS, newW, newN, newE) {
      s = newS; w = newW; n = newN; e = newE;
      markerNW.setLatLng([n, w]);
      markerSE.setLatLng([s, e]);
      rect.setBounds([[s, w], [n, e]]);
      map.fitBounds([[s, w], [n, e]], { padding: [80, 80] });
      updateStats();
    }

    let currentSelectedQuadIds = [];

    function updateStats() {
      document.getElementById('valWest').textContent = w.toFixed(4);
      document.getElementById('valSouth').textContent = s.toFixed(4);
      document.getElementById('valEast').textContent = e.toFixed(4);
      document.getElementById('valNorth').textContent = n.toFixed(4);

      const dLon = Math.abs(e - w);
      const dLat = Math.abs(n - s);
      const area = dLon * dLat;

      document.getElementById('valSize').textContent = `${dLon.toFixed(2)}° × ${dLat.toFixed(2)}°`;
      const areaEl = document.getElementById('valArea');
      const btnConfirm = document.getElementById('btnConfirm');
      const exceedsMax = maxAreaSqDeg !== null && area > maxAreaSqDeg;
      if (maxAreaSqDeg !== null) {
        areaEl.textContent = exceedsMax
          ? `${area.toFixed(2)} sq deg (Exceeds max ${maxAreaSqDeg.toFixed(2)}!)`
          : `${area.toFixed(2)} / ${maxAreaSqDeg.toFixed(2)} sq deg`;
        areaEl.className = exceedsMax ? 'warn' : '';
        if (btnConfirm) {
          btnConfirm.disabled = exceedsMax;
          btnConfirm.title = exceedsMax
            ? `Reduce selection box area below ${maxAreaSqDeg.toFixed(2)} sq deg`
            : '';
        }
      } else {
        areaEl.textContent = `${area.toFixed(2)} sq deg`;
      }

      const uqElem = document.getElementById('valUsgsQuads');
      if (uqElem) {
        const cols = Math.max(1, Math.ceil(e / 0.125 - 1e-5) - Math.floor(w / 0.125 + 1e-5));
        const rows = Math.max(1, Math.ceil(n / 0.125 - 1e-5) - Math.floor(s / 0.125 + 1e-5));
        uqElem.textContent = `~${cols * rows} quads`;
        uqElem.className = exceedsMax ? 'warn' : 'highlight';
      }

      const demElem = document.getElementById('valDemTiles');
      if (demElem) {
        const demCols = Math.max(1, Math.floor(e - 1e-5) - Math.floor(w + 1e-5) + 1);
        const demRows = Math.max(1, Math.floor(n - 1e-5) - Math.floor(s + 1e-5) + 1);
        demElem.textContent = `${demCols * demRows} tiles`;
        demElem.className = exceedsMax ? 'warn' : 'highlight';
      }

      if (isFsTopo && fstopoQuadItems.length > 0) {
        currentSelectedQuadIds = [];
        let selectedNames = [];
        let manualIncludedCount = 0;
        let manualExcludedCount = 0;

        fstopoQuadItems.forEach(item => {
          const q = item.data;
          const inRect = !(q.n <= s || q.s >= n || q.e <= w || q.w >= e);
          const isExcluded = manualExcluded.has(q.id);
          const isIncluded = manualIncluded.has(q.id);

          let isSelected = false;
          if (isExcluded) {
            isSelected = false;
            if (inRect) manualExcludedCount++;
          } else if (isIncluded) {
            isSelected = true;
            manualIncludedCount++;
          } else {
            isSelected = inRect;
          }

          if (isSelected) {
            currentSelectedQuadIds.push(q.id);
            if (selectedNames.length < 5) selectedNames.push(q.name);

            if (isIncluded) {
              item.layer.setStyle({
                color: '#3498db',
                weight: 2.5,
                fillColor: '#2ecc71',
                fillOpacity: 0.40
              });
            } else {
              item.layer.setStyle({
                color: '#2ecc71',
                weight: 2,
                dashArray: null,
                fillColor: '#2ecc71',
                fillOpacity: 0.35
              });
            }
          } else {
            if (isExcluded && inRect) {
              item.layer.setStyle({
                color: '#e74c3c',
                weight: 2,
                dashArray: '4, 4',
                fillColor: '#c0392b',
                fillOpacity: 0.20
              });
            } else {
              item.layer.setStyle({
                color: '#e67e22',
                weight: 1,
                dashArray: null,
                fillColor: '#f39c12',
                fillOpacity: 0.08
              });
            }
          }

          let statusBadge = '';
          if (isExcluded && inRect) {
            statusBadge = '<span style="color:#e74c3c;font-weight:bold;">✕ Manually Excluded</span>';
          } else if (isIncluded) {
            statusBadge = '<span style="color:#3498db;font-weight:bold;">✓ Manually Selected</span>';
          } else if (isSelected) {
            statusBadge = '<span style="color:#2ecc71;font-weight:bold;">✓ Selected (in box)</span>';
          } else {
            statusBadge = '<span style="color:#768390;">Not Selected</span>';
          }

          const actionHint = isSelected
            ? '<span style="color:#e74c3c;font-size:11px;">Ctrl+Click to Deselect</span>'
            : '<span style="color:#2ecc71;font-size:11px;">Ctrl+Click to Select</span>';

          item.layer.setTooltipContent(`<b>${q.name}</b><br>Block: ${q.block}<br>${statusBadge}<br>${actionHint}`);
        });

        const qElem = document.getElementById('valQuads');
        if (qElem) {
          let summary = `${currentSelectedQuadIds.length} quads`;
          let overrideNotes = [];
          if (manualIncludedCount > 0) overrideNotes.push(`+${manualIncludedCount} added`);
          if (manualExcludedCount > 0) overrideNotes.push(`-${manualExcludedCount} excluded`);
          if (overrideNotes.length > 0) {
            summary += ` (${overrideNotes.join(', ')})`;
          }
          if (selectedNames.length > 0) {
            summary += ` [${selectedNames.join(', ')}${currentSelectedQuadIds.length > 5 ? '...' : ''}]`;
          }
          qElem.textContent = summary;
        }

        const btnClear = document.getElementById('btnClearOverrides');
        if (btnClear) {
          btnClear.style.display = (manualIncluded.size > 0 || manualExcluded.size > 0) ? 'inline-block' : 'none';
        }
      }
    }

    updateStats();

    function resetToCoronado() {
      clearOverrides();
      setBounds(32.125, -111.0, 32.625, -110.5);
    }

    function resetToSedona() {
      clearOverrides();
      setBounds(34.75, -112.0, 35.125, -111.5);
    }

    function resetToYosemite() {
      clearOverrides();
      setBounds(37.5, -119.75, 37.875, -119.375);
    }

    function resetToFourCorners() {
      clearOverrides();
      setBounds(36.5, -112.5, 38.0, -109.0);
    }

    function resetToSierra() {
      clearOverrides();
      setBounds(36.0, -119.5, 38.5, -118.0);
    }

    function confirmSelection() {
      if (maxAreaSqDeg !== null && Math.abs(e - w) * Math.abs(n - s) > maxAreaSqDeg) {
        alert(`Selected area exceeds maximum allowed size (${maxAreaSqDeg.toFixed(2)} sq deg). Please shrink the selection box.`);
        return;
      }
      fetch('/submit', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          minLon: w,
          minLat: s,
          maxLon: e,
          maxLat: n,
          selectedQuadIds: currentSelectedQuadIds
        })
      }).then(async resp => {
        if (!resp.ok) {
          const msg = await resp.text();
          alert('Selection rejected: ' + msg);
          return;
        }
        document.getElementById('successModal').style.display = 'flex';
      }).catch(err => {
        alert('Error sending selection to console: ' + err);
      });
    }

    function cancelSelection() {
      fetch('/cancel', { method: 'POST' }).then(() => {
        window.close();
      });
    }
  </script>
</body>
</html>
""";
    }
}
