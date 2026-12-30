using DotNetDependencyGraph.Model;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetDependencyGraph.Rendering;

/// <summary>
/// Renders a self-contained interactive HTML page: the graph drawn on a canvas (pan &amp; zoom, culling and
/// level-of-detail, so large graphs stay fluid) plus a sidebar with a package filter and selectable tags.
/// For a selection the page highlights what it references or what references it, directly or transitively.
/// </summary>
internal static class HtmlRenderer
{
	private static readonly JsonSerializerOptions SERIALIZER_OPTIONS = new( )
	{
		// Keep the default encoder: it escapes '<' and '>', so the JSON can't close the script element.
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
	};

	public static string Render( DependencyGraph graph )
	{
		var layout = GraphLayout.Compute( graph );
		var placed = layout.Nodes.Values.ToList( );
		var index = placed.Select( ( p, i ) => (p.Node.Id, i) ).ToDictionary( x => x.Id, x => x.i, StringComparer.OrdinalIgnoreCase );

		var data = new
		{
			title = graph.Root.Name,
			generatedAt = DateTimeOffset.Now.ToString( "yyyy-MM-dd HH:mm" ),
			layout = new
			{
				width = Math.Round( layout.Width ),
				height = Math.Round( layout.Height ),
				nodeWidth = GraphLayout.NODE_WIDTH,
				headerHeight = GraphLayout.HEADER_HEIGHT,
				rowHeight = GraphLayout.ROW_HEIGHT,
				portY = GraphLayout.PORT_Y,
			},
			nodes = placed.Select( p => new
			{
				id = p.Node.Id,
				name = p.Node.Name,
				kind = StatusText.Of( p.Node.Kind ),
				version = p.Node.Version,
				latest = p.Node.LatestVersion,
				status = StatusText.Of( p.Node.Status ),
				update = p.Node.UpdateLevel == UpdateLevel.None ? null
					: p.Node.IsDirect ? StatusText.Of( p.Node.UpdateLevel ) : "transitive",
				root = p.Node == graph.Root ? true : ( bool? ) null,
				tip = Tooltip( p.Node ),
				x = Math.Round( p.X, 1 ),
				y = Math.Round( p.Y, 1 ),
				h = p.Height,
				rows = p.Rows.Select( r => new
				{
					l = r.Label.ToUpperInvariant( ),
					v = r.Value,
					c = r.Color,
					href = r.Link,
					adv = r.Advisories?.Select( a => new { id = a.Id, url = a.AdvisoryUrl } ),
				} ),
			} ),
			links = layout.Links.Select( l => new
			{
				f = index[l.From],
				t = index[l.To],
				label = l.Label,
				tr = l.Transitive ? true : ( bool? ) null,
			} ),
			fixes = graph.FixPaths.Select( f => new
			{
				v = index[f.Vulnerable.Id],
				severity = string.Join( ", ", f.Vulnerable.Vulnerabilities.Select( v => v.Severity ).Distinct( ) ),
				projects = f.Projects.Where( p => index.ContainsKey( p.Id ) ).Select( p => index[p.Id] ),
				// Packages hidden by --exclude are part of the text, but not of the graph.
				path = f.Packages.Where( p => index.ContainsKey( p.Id ) ).Select( p => index[p.Id] ),
				via = f.IsDirect ? null : FixText.Path( f ),
				text = FixText.Suggestion( f, graph.UpdatesChecked ),
			} ),
		};

		return TEMPLATE
			.Replace( "{{TITLE}}", WebUtility.HtmlEncode( $"Dependencies – {graph.Root.Name}" ) )
			.Replace( "{{DATA}}", JsonSerializer.Serialize( data, SERIALIZER_OPTIONS ) );
	}

	private static string Tooltip( DependencyNode node )
	{
		var lines = new List<string> { node.Version is null ? node.Name : $"{node.Name} {node.Version}" };
		lines.Add( $"{( node.Kind == NodeKind.Package && !node.IsDirect ? "transitive " : "" )}{StatusText.Of( node.Kind )} · {StatusText.WithUpdateLevel( node )}" + ( node.LatestVersion is null ? "" : $" (latest {node.LatestVersion})" ) );
		if ( node.Feed is not null )
		{
			lines.Add( $"Feed: {node.Feed}" );
		}
		if ( node.Path is not null )
		{
			lines.Add( node.Path );
		}
		lines.AddRange( node.Vulnerabilities.Select( v => $"{v.Severity}: {v.AdvisoryUrl}" ) );
		return string.Join( "\n", lines );
	}

	private const string TEMPLATE = """
		<!doctype html>
		<html lang="en">
		<head>
		<meta charset="utf-8">
		<meta name="viewport" content="width=device-width, initial-scale=1">
		<title>{{TITLE}}</title>
		<style>
		  :root {
		    color-scheme: dark;
		    --bg: #141414; --panel: #1b1b1b; --line: #2e2e2e; --text: #e8e8e8; --muted: #9a9a9a;
		    --accent: #4b8fe2; --vulnerable: #e5534b; --outdated: #e0a03a; --up-to-date: #57ab5a; --unknown: #8b8b8b;
		  }
		  * { box-sizing: border-box; }
		  html, body { margin: 0; height: 100%; background: var(--bg); color: var(--text);
		    font: 13px/1.4 Inter, "Segoe UI", system-ui, -apple-system, sans-serif; }
		  body { display: grid; grid-template-columns: 340px 1fr; }
		  .ui-side { display: flex; flex-direction: column; min-height: 0; height: 100vh; border-right: 1px solid var(--line); background: var(--panel); }
		  .ui-head { padding: 18px 18px 12px; border-bottom: 1px solid var(--line); }
		  .ui-head h1 { margin: 0 0 4px; font-size: 18px; font-weight: 600; word-break: break-all; }
		  .ui-muted { color: var(--muted); }
		  .ui-section { padding: 12px 18px; border-bottom: 1px solid var(--line); }
		  .ui-label { font-size: 11px; font-weight: 600; letter-spacing: .04em; text-transform: uppercase; color: var(--muted); margin-bottom: 8px; display: flex; justify-content: space-between; }
		  .ui-search { width: 100%; padding: 8px 10px; border-radius: 6px; border: 1px solid #3a3a3a; background: #111; color: var(--text); font: inherit; }
		  .ui-search:focus { outline: none; border-color: var(--accent); }
		  .ui-tags { display: flex; flex-wrap: wrap; gap: 6px; }
		  .ui-list { flex: 1; overflow: auto; padding: 12px 18px; }
		  .ui-group + .ui-group { margin-top: 14px; }
		  .ui-tag { display: inline-flex; align-items: center; gap: 6px; max-width: 100%; padding: 3px 9px; border-radius: 999px;
		    border: 1px solid #3a3a3a; background: #242424; color: var(--text); font: inherit; font-size: 12px; cursor: pointer; text-align: left; }
		  .ui-tag:hover { border-color: #5a5a5a; }
		  .ui-tag[aria-pressed="true"] { border-color: var(--accent); background: #1d2a3d; }
		  .ui-tag .ui-dot { width: 8px; height: 8px; border-radius: 2px; flex: none; }
		  .ui-tag .ui-name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
		  .ui-tag .ui-ver { color: var(--muted); flex: none; }
		  .ui-seg { display: flex; border: 1px solid #3a3a3a; border-radius: 6px; overflow: hidden; }
		  .ui-seg + .ui-seg { margin-top: 6px; }
		  .ui-seg button { flex: 1; padding: 6px 8px; border: 0; background: #242424; color: var(--muted); font: inherit; font-size: 12px; cursor: pointer; }
		  .ui-seg button + button { border-left: 1px solid #3a3a3a; }
		  .ui-seg button:hover { color: var(--text); }
		  .ui-seg button[aria-pressed="true"] { background: #1d2a3d; color: var(--text); box-shadow: inset 0 -2px 0 var(--accent); }
		  .ui-result .ui-tag { background: #1f2630; }
		  .ui-fix { display: block; width: 100%; padding: 8px 10px; border: 1px solid #3a3a3a; border-left: 3px solid var(--vulnerable); border-radius: 6px;
		    background: #242424; color: var(--text); font: inherit; font-size: 12px; text-align: left; cursor: pointer; overflow-wrap: anywhere; }
		  .ui-fix + .ui-fix { margin-top: 6px; }
		  .ui-fix:hover { border-color: #5a5a5a; border-left-color: var(--vulnerable); }
		  .ui-fix[aria-pressed="true"] { border-color: var(--accent); border-left-color: var(--vulnerable); background: #1d2a3d; }
		  .ui-fix b { font-weight: 600; }
		  .ui-fix .ui-sev { float: right; margin-left: 8px; color: var(--vulnerable); }
		  .ui-fix div { margin-top: 3px; }
		  .ui-kind { color: var(--muted); font-size: 10px; text-transform: uppercase; letter-spacing: .04em; flex: none; }
		  .ui-foot { padding: 12px 18px; border-top: 1px solid var(--line); display: flex; gap: 8px; align-items: center; flex-wrap: wrap; }
		  .ui-foot .ui-info { flex: 1 1 100%; }
		  .ui-btn { padding: 6px 10px; border-radius: 6px; border: 1px solid #3a3a3a; background: #262626; color: var(--text); font: inherit; cursor: pointer; }
		  .ui-btn:hover:not(:disabled) { border-color: #5a5a5a; }
		  .ui-btn:disabled { opacity: .4; cursor: default; }
		  .ui-stage { position: relative; overflow: hidden; height: 100vh; cursor: grab;
		    background-color: var(--bg); background-image: radial-gradient(circle, #262626 1px, transparent 1.2px); }
		  .ui-stage.ui-panning { cursor: grabbing; }
		  .ui-stage.ui-pointer { cursor: pointer; }
		  .ui-stage canvas { position: absolute; inset: 0; width: 100%; height: 100%; display: block; touch-action: none; }
		  .ui-zoom { position: absolute; right: 16px; bottom: 16px; display: flex; gap: 6px; }
		  .ui-zoom .ui-btn { min-width: 34px; }
		  .ui-hint { position: absolute; left: 16px; bottom: 16px; color: var(--muted); font-size: 12px; pointer-events: none; }
		  .ui-tip { position: absolute; z-index: 2; max-width: 520px; padding: 8px 10px; border-radius: 6px; border: 1px solid #3a3a3a;
		    background: #0f0f0f; color: var(--text); font-size: 12px; white-space: pre-wrap; word-break: break-all; pointer-events: none; display: none; }

		  @media (max-width: 760px) {
		    body { grid-template-columns: 1fr; grid-template-rows: auto 1fr; }
		    .ui-side { height: auto; max-height: 45vh; border-right: 0; border-bottom: 1px solid var(--line); }
		    .ui-stage { height: 55vh; }
		  }
		</style>
		</head>
		<body>
		<aside class="ui-side">
		  <div class="ui-head">
		    <h1 id="title"></h1>
		    <div class="ui-muted" id="summary"></div>
		  </div>
		  <div class="ui-section">
		    <input id="filter" class="ui-search" type="search" placeholder="Filter packages…" autocomplete="off">
		  </div>
		  <div class="ui-section">
		    <div class="ui-label">Status</div>
		    <div class="ui-tags" id="status-tags"></div>
		  </div>
		  <div class="ui-section" id="updates">
		    <div class="ui-label">Available updates</div>
		    <div class="ui-tags" id="update-tags"></div>
		  </div>
		  <div class="ui-section">
		    <div class="ui-label">Show for selection</div>
		    <div class="ui-seg" role="group" aria-label="Direction">
		      <button type="button" data-direction="dependencies" title="Solutions, projects and packages referenced by the selection">References</button>
		      <button type="button" data-direction="dependents" title="Solutions, projects and packages that reference the selection">Referenced by</button>
		    </div>
		    <div class="ui-seg" role="group" aria-label="Depth">
		      <button type="button" data-depth="direct">Direct only</button>
		      <button type="button" data-depth="transitive">Including transitive</button>
		    </div>
		  </div>
		  <div class="ui-list" id="list"></div>
		  <div class="ui-foot">
		    <div class="ui-info ui-muted" id="info">Click a tag or a card to select it, Ctrl+click to select several.</div>
		    <button class="ui-btn" id="select-matches" disabled>Select matches</button>
		    <button class="ui-btn" id="zoom-selection" disabled>Zoom to selection</button>
		    <button class="ui-btn" id="clear" disabled>Clear</button>
		  </div>
		</aside>
		<main class="ui-stage" id="stage">
		  <canvas id="graph" aria-label="Dependency graph"></canvas>
		  <div class="ui-tip" id="tip"></div>
		  <div class="ui-zoom">
		    <button class="ui-btn" id="zoom-in" title="Zoom in">+</button>
		    <button class="ui-btn" id="zoom-out" title="Zoom out">−</button>
		    <button class="ui-btn" id="zoom-fit" title="Fit to screen">Fit</button>
		  </div>
		  <div class="ui-hint">Scroll to zoom · drag to pan · click to select · Ctrl+click to add</div>
		</main>
		<script type="application/json" id="data">{{DATA}}</script>
		<script>
		(function () {
		  "use strict";
		  var data = JSON.parse(document.getElementById("data").textContent);
		  var L = data.layout;
		  var nodes = data.nodes, links = data.links;
		  var stage = document.getElementById("stage");
		  var canvas = document.getElementById("graph");
		  var ctx = canvas.getContext("2d");
		  var tip = document.getElementById("tip");
		  var STATUSES = ["vulnerable", "outdated", "up-to-date", "unknown"];
		  var UPDATES = {
		    major: "Direct references with a new major version (breaking changes likely)",
		    minor: "Direct references with a new minor version",
		    patch: "Direct references with a new patch version",
		    transitive: "Transitive packages with a newer version; they usually follow their direct reference"
		  };
		  var COLORS = { "vulnerable": "#e5534b", "outdated": "#e0a03a", "up-to-date": "#57ab5a", "unknown": "#8b8b8b" };
		  var FONT = 'Inter, "Segoe UI", system-ui, -apple-system, sans-serif';
		  var F_NAME = "600 15px " + FONT, F_BADGE = "11px " + FONT, F_LABEL = "600 11px " + FONT,
		      F_VALUE = "13px " + FONT, F_EDGE = "11px " + FONT;
		  var W = L.nodeWidth;

		  // ------------------------------------------------------------ graph structure (by node index)
		  var children = nodes.map(function () { return []; });
		  var parents = nodes.map(function () { return []; });
		  var outLinks = nodes.map(function () { return []; });
		  var inLinks = nodes.map(function () { return []; });
		  links.forEach(function (l, i) {
		    children[l.f].push(l.t); parents[l.t].push(l.f);
		    outLinks[l.f].push(i); inLinks[l.t].push(i);
		  });

		  // ------------------------------------------------------------ precomputed geometry & text
		  // Text is measured once at world scale; drawing then only does fillText with cached strings.
		  function fitText(text, max, font, middle) {
		    ctx.font = font;
		    if (ctx.measureText(text).width <= max) return text;
		    var lo = 1, hi = text.length, best = "…";
		    while (lo <= hi) {
		      var n = (lo + hi) >> 1;
		      var head = middle ? Math.ceil(n / 2) : n, tail = middle ? n - head : 0;
		      var s = text.slice(0, head) + "…" + (tail ? text.slice(text.length - tail) : "");
		      if (ctx.measureText(s).width <= max) { best = s; lo = n + 1; } else hi = n - 1;
		    }
		    return best;
		  }

		  nodes.forEach(function (n) {
		    n.w = W;
		    n.color = COLORS[n.status] || COLORS.unknown;
		    n.badge = n.kind === "solution" ? "Solution" : n.kind === "project" ? "Project" : "Package";
		    ctx.font = F_BADGE;
		    n.badgeW = ctx.measureText(n.badge).width + 16;
		    n.badgeX = W - 14 - n.badgeW;
		    n.nameText = fitText(n.name, n.badgeX - 42 - 10, F_NAME, true);
		    n.hits = []; // clickable link areas in card coordinates
		    var y = L.headerHeight + 2;
		    n.rowsDrawn = n.rows.map(function (r) {
		      var baseline = y + 16;
		      ctx.font = F_LABEL;
		      var labelW = ctx.measureText(r.l).width;
		      var room = W - 36 - labelW - 14;
		      var row = { label: r.l, baseline: baseline, color: r.c || "#d8d8d8", parts: [] };
		      if (r.adv) {
		        // Advisory ids right-aligned, as many as fit; each id is a link.
		        ctx.font = F_VALUE;
		        var shown = [], used = 0;
		        for (var i = 0; i < r.adv.length; i++) {
		          var w = ctx.measureText(r.adv[i].id + ", ").width;
		          if (shown.length && used + w + 24 > room) break;
		          shown.push(r.adv[i]); used += w;
		        }
		        var rest = r.adv.length - shown.length;
		        var x = W - 18;
		        if (rest) {
		          var restText = ", +" + rest;
		          var rw = ctx.measureText(restText).width;
		          row.parts.push({ text: restText, x: x, color: "#d8d8d8" });
		          x -= rw;
		        }
		        for (var j = shown.length - 1; j >= 0; j--) {
		          var sep = j < shown.length - 1 ? ", " : "";
		          if (sep) {
		            row.parts.push({ text: sep, x: x, color: "#d8d8d8" });
		            x -= ctx.measureText(sep).width;
		          }
		          var idW = ctx.measureText(shown[j].id).width;
		          row.parts.push({ text: shown[j].id, x: x, color: COLORS.vulnerable });
		          n.hits.push({ x: x - idW, y: baseline - 13, w: idW, h: 18, href: shown[j].url });
		          x -= idW;
		        }
		      } else {
		        var text = fitText(r.v, room - (r.href ? 16 : 0), F_VALUE, false) + (r.href ? " ↗" : "");
		        row.parts.push({ text: text, x: W - 18, color: row.color });
		        if (r.href) {
		          ctx.font = F_VALUE;
		          var tw = ctx.measureText(text).width;
		          n.hits.push({ x: W - 18 - tw, y: baseline - 13, w: tw, h: 18, href: r.href });
		        }
		      }
		      y += L.rowHeight;
		      return row;
		    });
		  });

		  links.forEach(function (l) {
		    var a = nodes[l.f], b = nodes[l.t];
		    l.x1 = a.x + W; l.y1 = a.y + L.portY;
		    l.x2 = b.x - 2; l.y2 = b.y + L.portY;
		    l.dx = Math.max(60, (l.x2 - l.x1) * 0.5);
		    l.color = b.color;
		    l.minX = Math.min(l.x1, l.x2); l.maxX = Math.max(l.x1, l.x2);
		    l.minY = Math.min(l.y1, l.y2); l.maxY = Math.max(l.y1, l.y2);
		    if (l.label) {
		      ctx.font = F_EDGE;
		      l.labelText = fitText(l.label, 140, F_EDGE, false);
		    }
		  });

		  // ------------------------------------------------------------ state
		  var selected = new Set();       // node indices
		  var selectedStatus = new Set(); // names of status and update tags
		  var selectedFix = null;         // entry of data.fixes whose path is shown
		  var filterText = "";
		  var mode = { direction: "dependencies", depth: "transitive" };
		  try {
		    var saved = JSON.parse(localStorage.getItem("depgraph-mode") || "null");
		    if (saved && saved.direction && saved.depth) mode = saved;
		  } catch (e) { /* storage unavailable */ }

		  var start = new Set(), hlNodes = new Set(), hlLinks = new Set();
		  var matchSet = null; // node indices matching the filter (when filtering without selection)

		  var view = { s: 1, tx: 0, ty: 0 }; // screen = world * s + t
		  var size = { w: 0, h: 0, dpr: 1 };

		  // ------------------------------------------------------------ drawing
		  var dirty = false;
		  function requestDraw() {
		    if (dirty) return;
		    dirty = true;
		    requestAnimationFrame(function () { dirty = false; draw(); });
		  }

		  function resize() {
		    var r = stage.getBoundingClientRect();
		    size.dpr = window.devicePixelRatio || 1;
		    size.w = r.width; size.h = r.height;
		    canvas.width = Math.max(1, Math.round(r.width * size.dpr));
		    canvas.height = Math.max(1, Math.round(r.height * size.dpr));
		    requestDraw();
		  }

		  function roundRect(x, y, w, h, r) {
		    ctx.moveTo(x + r, y);
		    ctx.arcTo(x + w, y, x + w, y + h, r);
		    ctx.arcTo(x + w, y + h, x, y + h, r);
		    ctx.arcTo(x, y + h, x, y, r);
		    ctx.arcTo(x, y, x + w, y, r);
		    ctx.closePath();
		  }

		  function draw() {
		    var s = view.s, dpr = size.dpr;
		    ctx.setTransform(1, 0, 0, 1, 0, 0);
		    ctx.clearRect(0, 0, canvas.width, canvas.height);
		    ctx.setTransform(dpr * s, 0, 0, dpr * s, dpr * view.tx, dpr * view.ty);

		    // Background dots follow pan & zoom (CSS, no canvas work).
		    var grid = 24 * s;
		    stage.style.backgroundSize = grid + "px " + grid + "px";
		    stage.style.backgroundPosition = view.tx + "px " + view.ty + "px";
		    stage.style.backgroundImage = grid < 6 ? "none" : "";

		    // Visible world rectangle for culling.
		    var vx1 = -view.tx / s, vy1 = -view.ty / s, vx2 = vx1 + size.w / s, vy2 = vy1 + size.h / s;
		    var dim = start.size > 0 || matchSet !== null;

		    // Level of detail by zoom: details only where they are readable.
		    var showRows = s >= 0.45, showText = s >= 0.18, showLabels = s >= 0.6, dashes = s >= 0.35;

		    // Edges: batched per (color, dashed, emphasis) – one path & stroke per batch.
		    var batches = {};
		    for (var i = 0; i < links.length; i++) {
		      var l = links[i];
		      if (l.maxX < vx1 || l.minX > vx2 || l.maxY + 40 < vy1 || l.minY - 40 > vy2) continue;
		      var level = !dim ? 1 : (start.size && hlLinks.has(i)) ? 2 : 0;
		      var key = l.color + "|" + (l.tr && dashes ? 1 : 0) + "|" + level;
		      (batches[key] || (batches[key] = { color: l.color, dashed: l.tr && dashes, level: level, items: [] })).items.push(l);
		    }
		    var order = Object.keys(batches).map(function (k) { return batches[k]; }).sort(function (a, b) { return a.level - b.level; });
		    order.forEach(function (b) {
		      ctx.globalAlpha = b.level === 0 ? 0.05 : b.level === 1 ? 0.55 : 1;
		      ctx.strokeStyle = b.color;
		      // World-unit width like the SVG, but never thinner than ~0.8px on screen.
		      var lw = b.level === 2 ? 2.4 : 1.4;
		      ctx.lineWidth = lw * s < 0.8 ? 0.8 / s : lw;
		      ctx.setLineDash(b.dashed ? [5, 4] : []);
		      ctx.beginPath();
		      b.items.forEach(function (l) {
		        ctx.moveTo(l.x1, l.y1);
		        ctx.bezierCurveTo(l.x1 + l.dx, l.y1, l.x2 - l.dx, l.y2, l.x2, l.y2);
		      });
		      ctx.stroke();
		      // Arrow heads.
		      ctx.setLineDash([]);
		      ctx.fillStyle = b.color;
		      ctx.beginPath();
		      b.items.forEach(function (l) {
		        ctx.moveTo(l.x2, l.y2);
		        ctx.lineTo(l.x2 - 9, l.y2 - 4.5);
		        ctx.lineTo(l.x2 - 9, l.y2 + 4.5);
		        ctx.closePath();
		      });
		      ctx.fill();
		      if (showLabels && b.level > 0) {
		        ctx.font = F_EDGE;
		        ctx.textAlign = "center";
		        ctx.lineJoin = "round";
		        ctx.lineWidth = 4;
		        ctx.strokeStyle = "#141414";
		        ctx.globalAlpha = b.level === 2 ? 1 : 0.85;
		        b.items.forEach(function (l) {
		          if (!l.labelText) return;
		          var mx = (l.x1 + l.x2) / 2, my = (l.y1 + l.y2) / 2 - 4;
		          ctx.strokeText(l.labelText, mx, my);
		          ctx.fillText(l.labelText, mx, my);
		        });
		      }
		    });
		    ctx.setLineDash([]);
		    ctx.textAlign = "left";

		    // Cards: dimmed ones first, highlighted ones on top.
		    var dimmed = [], lit = [];
		    for (var n = 0; n < nodes.length; n++) {
		      var node = nodes[n];
		      if (node.x > vx2 || node.x + W < vx1 || node.y > vy2 || node.y + node.h < vy1) continue;
		      var on = !dim || hlNodes.has(n) || (matchSet !== null && matchSet.has(n));
		      (on ? lit : dimmed).push(n);
		    }
		    ctx.globalAlpha = 0.14;
		    dimmed.forEach(function (n) { drawCard(n, showRows, showText); });
		    ctx.globalAlpha = 1;
		    lit.forEach(function (n) { drawCard(n, showRows, showText); });

		    // Zoomed out with a selection/filter: card text is too small, so label the
		    // highlighted cards in screen space instead.
		    if (!showText && dim && lit.length <= 400) {
		      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
		      ctx.font = "600 12px " + FONT;
		      ctx.lineJoin = "round";
		      ctx.lineWidth = 4;
		      ctx.strokeStyle = "#141414";
		      lit.forEach(function (i) {
		        var n = nodes[i];
		        var sx = n.x * s + view.tx, sy = n.y * s + view.ty - 5;
		        ctx.fillStyle = start.has(i) ? "#8fb8ef" : "#e8e8e8";
		        ctx.strokeText(n.name, sx, sy);
		        ctx.fillText(n.name, sx, sy);
		      });
		    }
		  }

		  function drawCard(i, showRows, showText) {
		    var n = nodes[i];
		    ctx.save();
		    ctx.translate(n.x, n.y);

		    ctx.beginPath();
		    roundRect(0, 0, W, n.h, 8);
		    ctx.fillStyle = "#222222";
		    ctx.fill();
		    var sel = start.has(i), match = matchSet !== null && matchSet.has(i);
		    ctx.strokeStyle = sel || n.root ? "#4b8fe2" : match ? "#8f86e8" : "#3a3a3a";
		    ctx.lineWidth = sel ? 3 : n.root ? 2.5 : match ? 2 : 1.5;
		    ctx.stroke();

		    ctx.fillStyle = n.color;
		    ctx.beginPath();
		    roundRect(18, L.portY - 7, 14, 14, 3);
		    ctx.fill();

		    if (showText) {
		      ctx.font = F_NAME;
		      ctx.fillStyle = "#f0f0f0";
		      ctx.fillText(n.nameText, 42, L.portY + 5);

		      ctx.beginPath();
		      roundRect(n.badgeX, L.portY - 10, n.badgeW, 20, 4);
		      ctx.fillStyle = "#333333";
		      ctx.fill();
		      ctx.strokeStyle = "#444444";
		      ctx.lineWidth = 1;
		      ctx.stroke();
		      ctx.font = F_BADGE;
		      ctx.fillStyle = "#cfcfcf";
		      ctx.fillText(n.badge, n.badgeX + 8, L.portY + 4);
		    }

		    if (showRows) {
		      ctx.strokeStyle = "#2f2f2f";
		      ctx.lineWidth = 1;
		      ctx.beginPath();
		      ctx.moveTo(0, L.headerHeight - 4);
		      ctx.lineTo(W, L.headerHeight - 4);
		      ctx.stroke();
		      n.rowsDrawn.forEach(function (row) {
		        ctx.font = F_LABEL;
		        ctx.fillStyle = "#a0a0a0";
		        ctx.textAlign = "left";
		        ctx.fillText(row.label, 18, row.baseline);
		        ctx.font = F_VALUE;
		        ctx.textAlign = "right";
		        row.parts.forEach(function (p) {
		          ctx.fillStyle = p.color;
		          ctx.fillText(p.text, p.x, row.baseline);
		        });
		      });
		      ctx.textAlign = "left";
		    }

		    ctx.fillStyle = "#8f86e8";
		    ctx.beginPath();
		    ctx.arc(0, L.portY, 4, 0, Math.PI * 2);
		    ctx.arc(W, L.portY, 4, 0, Math.PI * 2);
		    ctx.fill();
		    ctx.restore();
		  }

		  // ------------------------------------------------------------ hit testing
		  function toWorld(clientX, clientY) {
		    var r = stage.getBoundingClientRect();
		    return { x: (clientX - r.left - view.tx) / view.s, y: (clientY - r.top - view.ty) / view.s };
		  }

		  function hit(clientX, clientY) {
		    var p = toWorld(clientX, clientY);
		    // Topmost card wins (cards don't overlap in the layout, but be safe).
		    for (var i = nodes.length - 1; i >= 0; i--) {
		      var n = nodes[i];
		      if (p.x < n.x || p.x > n.x + W || p.y < n.y || p.y > n.y + n.h) continue;
		      var lx = p.x - n.x, ly = p.y - n.y, href = null;
		      if (view.s >= 0.45) {
		        for (var h = 0; h < n.hits.length; h++) {
		          var a = n.hits[h];
		          if (lx >= a.x && lx <= a.x + a.w && ly >= a.y && ly <= a.y + a.h) { href = a.href; break; }
		        }
		      }
		      return { index: i, href: href };
		    }
		    return null;
		  }

		  // ------------------------------------------------------------ header
		  var packages = [], projects = [];
		  nodes.forEach(function (n, i) {
		    if (n.kind === "package") packages.push(i);
		    else if (n.kind === "project") projects.push(i);
		  });
		  document.getElementById("title").textContent = data.title;
		  document.getElementById("summary").textContent =
		    projects.length + " project" + (projects.length === 1 ? "" : "s") + " · " + packages.length + " packages · generated " + data.generatedAt;

		  // ------------------------------------------------------------ sidebar
		  function tag(label, version, status, pressed, onClick, title) {
		    var b = document.createElement("button");
		    b.type = "button";
		    b.className = "ui-tag";
		    b.setAttribute("aria-pressed", pressed ? "true" : "false");
		    if (title) b.title = title;
		    var dot = document.createElement("span");
		    dot.className = "ui-dot";
		    dot.style.background = "var(--" + status + ")";
		    var name = document.createElement("span");
		    name.className = "ui-name";
		    name.textContent = label;
		    b.appendChild(dot);
		    b.appendChild(name);
		    if (version) {
		      var v = document.createElement("span");
		      v.className = "ui-ver";
		      v.textContent = version;
		      b.appendChild(v);
		    }
		    b.addEventListener("click", onClick);
		    return b;
		  }

		  function renderPackageTags(boxId, names, matchesName, color, title) {
		    var box = document.getElementById(boxId);
		    box.textContent = "";
		    names.forEach(function (s) {
		      var count = packages.filter(function (i) { return matchesName(nodes[i], s); }).length;
		      if (!count) return;
		      box.appendChild(tag(s, String(count), color(s), selectedStatus.has(s), function (e) {
		        selectStatus(s, additive(e));
		        update(true);
		      }, title(s)));
		    });
		    return box.childNodes.length;
		  }

		  function renderStatusTags() {
		    renderPackageTags("status-tags", STATUSES, function (n, s) { return n.status === s; },
		      function (s) { return s; }, function () { return ""; });
		    var updates = renderPackageTags("update-tags", Object.keys(UPDATES), function (n, s) { return n.update === s; },
		      function (s) { return s === "transitive" ? "unknown" : "outdated"; }, function (s) { return UPDATES[s]; });
		    document.getElementById("updates").style.display = updates ? "" : "none";
		  }

		  function renderFixes(list) {
		    var fixes = data.fixes.filter(function (f) { return matches(f.v) || f.path.some(matches); });
		    if (!fixes.length) return;
		    var section = document.createElement("div");
		    section.className = "ui-group";
		    section.innerHTML = '<div class="ui-label"><span>Fix vulnerabilities</span><span></span></div>';
		    section.firstChild.lastChild.textContent = fixes.length;
		    fixes.forEach(function (f) {
		      var b = document.createElement("button");
		      b.type = "button";
		      b.className = "ui-fix";
		      b.setAttribute("aria-pressed", f === selectedFix ? "true" : "false");
		      b.innerHTML = '<span class="ui-sev"></span><b></b> <span class="ui-muted"></span>';
		      b.childNodes[0].textContent = f.severity;
		      b.childNodes[1].textContent = nodes[f.v].name;
		      b.childNodes[3].textContent = nodes[f.v].version;
		      [[f.via && "via " + f.via, "ui-muted"], [f.text, ""]].forEach(function (line) {
		        if (!line[0]) return;
		        var d = document.createElement("div");
		        d.className = line[1];
		        d.textContent = line[0];
		        b.appendChild(d);
		      });
		      b.addEventListener("click", function () {
		        var again = f === selectedFix;
		        clearSelection();
		        selectedFix = again ? null : f;
		        update(true);
		      });
		      section.appendChild(b);
		    });
		    list.appendChild(section);
		  }

		  function matches(i) {
		    return !filterText || nodes[i].name.toLowerCase().indexOf(filterText) >= 0;
		  }

		  var KIND_ORDER = { solution: 0, project: 1, package: 2 };
		  function byName(a, b) { return nodes[a].name.localeCompare(nodes[b].name, undefined, { sensitivity: "base" }); }

		  function resultTitle() {
		    return (mode.direction === "dependencies" ? "References" : "Referenced by") +
		      (mode.depth === "direct" ? " · direct" : " · incl. transitive");
		  }

		  function group(list, title, count, items, className, pressed, withKind) {
		    var section = document.createElement("div");
		    section.className = "ui-group" + (className ? " " + className : "");
		    var label = document.createElement("div");
		    label.className = "ui-label";
		    label.innerHTML = "<span></span><span></span>";
		    label.firstChild.textContent = title;
		    label.lastChild.textContent = count;
		    section.appendChild(label);
		    var box = document.createElement("div");
		    box.className = "ui-tags";
		    items.forEach(function (i) {
		      var n = nodes[i];
		      var t = tag(n.name, withKind && n.kind !== "package" ? null : n.version, n.status, pressed(i), function (e) {
		        selectNode(i, additive(e));
		        update(true);
		      }, n.tip);
		      if (withKind && n.kind !== "package") {
		        var k = document.createElement("span");
		        k.className = "ui-kind";
		        k.textContent = n.kind;
		        t.appendChild(k);
		      }
		      box.appendChild(t);
		    });
		    if (!items.length) box.innerHTML = '<span class="ui-muted">Nothing found.</span>';
		    section.appendChild(box);
		    list.appendChild(section);
		  }

		  function renderList() {
		    var list = document.getElementById("list");
		    var scroll = list.scrollTop;
		    list.textContent = "";
		    if (start.size && !selectedFix) {
		      var reached = [];
		      hlNodes.forEach(function (i) { if (!start.has(i)) reached.push(i); });
		      reached.sort(function (a, b) { return KIND_ORDER[nodes[a].kind] - KIND_ORDER[nodes[b].kind] || byName(a, b); });
		      group(list, resultTitle(), String(reached.length), reached, "ui-result", function () { return false; }, true);
		    }
		    renderFixes(list);
		    [["Projects", projects], ["Packages", packages]].forEach(function (g) {
		      var items = g[1].filter(matches).sort(byName);
		      if (!items.length) return;
		      group(list, g[0], items.length + (filterText ? " / " + g[1].length : ""), items, null,
		        function (i) { return start.has(i); }, false);
		    });
		    if (!list.childNodes.length) list.innerHTML = '<div class="ui-muted">No package matches the filter.</div>';
		    list.scrollTop = selectedFix ? scroll : 0;
		  }

		  // Plain click: single selection (replaces nodes and status tags; clicking the only selected
		  // item again clears it). Ctrl/Cmd+click: add to or remove from the current selection.
		  function additive(e) { return !!e && (e.ctrlKey || e.metaKey); }

		  function clearSelection() { selected.clear(); selectedStatus.clear(); selectedFix = null; }

		  function selectNode(i, add) {
		    selectedFix = null;
		    if (add) {
		      if (selected.has(i)) selected.delete(i); else selected.add(i);
		      return;
		    }
		    var only = selected.size === 1 && selected.has(i) && !selectedStatus.size;
		    selected.clear(); selectedStatus.clear();
		    if (!only) selected.add(i);
		  }

		  function selectStatus(s, add) {
		    selectedFix = null;
		    if (add) {
		      if (selectedStatus.has(s)) selectedStatus.delete(s); else selectedStatus.add(s);
		      return;
		    }
		    var only = selectedStatus.size === 1 && selectedStatus.has(s) && !selected.size;
		    selected.clear(); selectedStatus.clear();
		    if (!only) selectedStatus.add(s);
		  }

		  function renderModeButtons() {
		    document.querySelectorAll("[data-direction]").forEach(function (b) {
		      b.setAttribute("aria-pressed", b.getAttribute("data-direction") === mode.direction ? "true" : "false");
		    });
		    document.querySelectorAll("[data-depth]").forEach(function (b) {
		      b.setAttribute("aria-pressed", b.getAttribute("data-depth") === mode.depth ? "true" : "false");
		    });
		  }

		  function setMode(key, value) {
		    mode[key] = value;
		    try { localStorage.setItem("depgraph-mode", JSON.stringify(mode)); } catch (e) { /* ignore */ }
		    update(true);
		  }
		  document.querySelectorAll("[data-direction]").forEach(function (b) {
		    b.addEventListener("click", function () { setMode("direction", b.getAttribute("data-direction")); });
		  });
		  document.querySelectorAll("[data-depth]").forEach(function (b) {
		    b.addEventListener("click", function () { setMode("depth", b.getAttribute("data-depth")); });
		  });

		  // ------------------------------------------------------------ selection
		  // Selection plus everything reached in the chosen direction (one step, or transitively),
		  // together with the traversed links.
		  function traverse() {
		    var down = mode.direction === "dependencies";
		    var next = down ? children : parents, via = down ? outLinks : inLinks;
		    var seen = new Set(start), used = new Set();
		    var frontier = Array.from(start);
		    var maxDepth = mode.depth === "direct" ? 1 : Infinity;
		    for (var depth = 0; depth < maxDepth && frontier.length; depth++) {
		      var following = [];
		      frontier.forEach(function (i) {
		        via[i].forEach(function (li) { used.add(li); });
		        next[i].forEach(function (o) { if (!seen.has(o)) { seen.add(o); following.push(o); } });
		      });
		      frontier = following;
		    }
		    hlNodes = seen;
		    hlLinks = used;
		  }

		  // A fix shows exactly one way: projects → direct reference → … → vulnerable package.
		  function showFixPath(fix) {
		    start = new Set([fix.v]);
		    hlNodes = new Set(fix.projects.concat(fix.path));
		    hlLinks = new Set();
		    links.forEach(function (l, i) {
		      var at = fix.path.indexOf(l.t);
		      if (at === 0 ? fix.projects.indexOf(l.f) >= 0 : at > 0 && fix.path[at - 1] === l.f) hlLinks.add(i);
		    });
		  }

		  function update(zoom) {
		    start = new Set(selected);
		    if (selectedStatus.size) packages.forEach(function (i) { if (selectedStatus.has(nodes[i].status) || selectedStatus.has(nodes[i].update)) start.add(i); });
		    if (selectedFix) showFixPath(selectedFix); else traverse();
		    if (!start.size) hlNodes = new Set();
		    matchSet = null;
		    if (!start.size && filterText) {
		      matchSet = new Set();
		      nodes.forEach(function (n, i) { if (n.kind !== "solution" && matches(i)) matchSet.add(i); });
		    }

		    var found = hlNodes.size - start.size;
		    document.getElementById("info").textContent = selectedFix ? "How " + nodes[selectedFix.v].name + " gets into the solution" : start.size
		      ? start.size + " selected · " + resultTitle().toLowerCase() + ": " + found + " item" + (found === 1 ? "" : "s")
		      : "Click a tag or a card to select it, Ctrl+click to select several.";
		    document.getElementById("clear").disabled = !start.size;
		    document.getElementById("zoom-selection").disabled = !start.size;
		    document.getElementById("select-matches").disabled = !filterText;

		    renderModeButtons();
		    renderStatusTags();
		    renderList();
		    if (zoom && start.size) zoomTo(hlNodes);
		    requestDraw();
		  }

		  // ------------------------------------------------------------ pan & zoom
		  function fit(x, y, w, h, pad) {
		    var s = Math.min((size.w - pad * 2) / w, (size.h - pad * 2) / h);
		    view.s = Math.min(Math.max(s, 0.02), 1); // never zoom in beyond 1:1 when fitting
		    view.tx = size.w / 2 - (x + w / 2) * view.s;
		    view.ty = size.h / 2 - (y + h / 2) * view.s;
		    requestDraw();
		  }

		  function fitAll() { fit(0, 0, L.width, L.height, 20); }

		  function zoomTo(set) {
		    var x1 = Infinity, y1 = Infinity, x2 = -Infinity, y2 = -Infinity;
		    set.forEach(function (i) {
		      var n = nodes[i];
		      x1 = Math.min(x1, n.x); y1 = Math.min(y1, n.y);
		      x2 = Math.max(x2, n.x + W); y2 = Math.max(y2, n.y + n.h);
		    });
		    if (x1 !== Infinity) fit(x1, y1, x2 - x1, y2 - y1, 60);
		  }

		  function zoomAt(factor, sx, sy) {
		    var s = Math.min(Math.max(view.s * factor, 0.02), 3);
		    factor = s / view.s;
		    view.tx = sx - (sx - view.tx) * factor;
		    view.ty = sy - (sy - view.ty) * factor;
		    view.s = s;
		    requestDraw();
		  }

		  stage.addEventListener("wheel", function (e) {
		    e.preventDefault();
		    var r = stage.getBoundingClientRect();
		    zoomAt(Math.exp(-e.deltaY * 0.0015), e.clientX - r.left, e.clientY - r.top);
		  }, { passive: false });

		  var drag = null, tipTimer = null;
		  function hideTip() { clearTimeout(tipTimer); tip.style.display = "none"; }

		  canvas.addEventListener("pointerdown", function (e) {
		    if (e.button !== 0) return;
		    hideTip();
		    drag = { x: e.clientX, y: e.clientY, tx: view.tx, ty: view.ty, moved: false };
		    canvas.setPointerCapture(e.pointerId);
		  });
		  canvas.addEventListener("pointermove", function (e) {
		    if (drag) {
		      var dx = e.clientX - drag.x, dy = e.clientY - drag.y;
		      if (!drag.moved && Math.abs(dx) + Math.abs(dy) < 4) return;
		      drag.moved = true;
		      stage.classList.add("ui-panning");
		      view.tx = drag.tx + dx;
		      view.ty = drag.ty + dy;
		      requestDraw();
		      return;
		    }
		    var h = hit(e.clientX, e.clientY);
		    stage.classList.toggle("ui-pointer", !!h);
		    hideTip();
		    if (h) {
		      var r = stage.getBoundingClientRect();
		      var px = e.clientX - r.left + 14, py = e.clientY - r.top + 14;
		      tipTimer = setTimeout(function () {
		        tip.textContent = h.href ? h.href : nodes[h.index].tip;
		        tip.style.display = "block";
		        tip.style.left = Math.min(px, r.width - tip.offsetWidth - 8) + "px";
		        tip.style.top = Math.min(py, r.height - tip.offsetHeight - 8) + "px";
		      }, 450);
		    }
		  });
		  canvas.addEventListener("pointerleave", function () { hideTip(); stage.classList.remove("ui-pointer"); });
		  canvas.addEventListener("pointerup", function (e) {
		    if (!drag) return;
		    var wasDrag = drag.moved;
		    drag = null;
		    stage.classList.remove("ui-panning");
		    if (wasDrag) return;
		    var h = hit(e.clientX, e.clientY);
		    if (!h) return;
		    if (h.href) { window.open(h.href, "_blank", "noopener"); return; }
		    selectNode(h.index, additive(e));
		    update(false);
		  });

		  function center() { return { x: size.w / 2, y: size.h / 2 }; }
		  document.getElementById("zoom-in").addEventListener("click", function () { var c = center(); zoomAt(1.3, c.x, c.y); });
		  document.getElementById("zoom-out").addEventListener("click", function () { var c = center(); zoomAt(1 / 1.3, c.x, c.y); });
		  document.getElementById("zoom-fit").addEventListener("click", fitAll);
		  document.getElementById("zoom-selection").addEventListener("click", function () { zoomTo(hlNodes); });
		  document.getElementById("clear").addEventListener("click", function () {
		    clearSelection(); update(false);
		  });
		  document.getElementById("select-matches").addEventListener("click", function (e) {
		    if (additive(e)) selectedFix = null; else clearSelection();
		    nodes.forEach(function (n, i) { if (n.kind !== "solution" && matches(i)) selected.add(i); });
		    update(true);
		  });

		  var filterInput = document.getElementById("filter"), filterTimer = null;
		  filterInput.addEventListener("input", function () {
		    clearTimeout(filterTimer);
		    filterTimer = setTimeout(function () {
		      filterText = filterInput.value.trim().toLowerCase();
		      update(false);
		    }, 120);
		  });
		  document.addEventListener("keydown", function (e) {
		    if (e.key === "Escape") {
		      if (document.activeElement === filterInput && filterInput.value) {
		        filterInput.value = ""; filterText = "";
		      } else {
		        clearSelection();
		      }
		      update(false);
		    } else if (e.key === "/" && document.activeElement !== filterInput) {
		      e.preventDefault(); filterInput.focus();
		    }
		  });

		  // Keep the center of the view when the window is resized.
		  window.addEventListener("resize", function () {
		    var cx = (size.w / 2 - view.tx) / view.s, cy = (size.h / 2 - view.ty) / view.s;
		    resize();
		    view.tx = size.w / 2 - cx * view.s;
		    view.ty = size.h / 2 - cy * view.s;
		  });

		  resize();
		  fitAll();
		  update(false);
		})();
		</script>
		</body>
		</html>
		""";
}