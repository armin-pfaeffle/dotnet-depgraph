using DotNetDependencyGraph.Model;
using System.Globalization;
using System.Net;
using System.Text;

namespace DotNetDependencyGraph.Rendering;

/// <summary>
/// Renders the graph as a standalone SVG in a node-editor style: cards laid out left to right in layers
/// (root on the left), connected by bezier curves.
/// </summary>
internal static class SvgRenderer
{
	private const double NODE_WIDTH = GraphLayout.NODE_WIDTH;
	private const double HEADER_HEIGHT = GraphLayout.HEADER_HEIGHT;
	private const double ROW_HEIGHT = GraphLayout.ROW_HEIGHT;
	private const double PORT_Y = GraphLayout.PORT_Y;
	private const double MARGIN = GraphLayout.MARGIN;
	private const double LEGEND_HEIGHT = 96;

	public static string Render( DependencyGraph graph )
	{
		var layout = GraphLayout.Compute( graph, LEGEND_HEIGHT );
		return Draw( graph, layout.Nodes, layout.Links );
	}

	// ---------------------------------------------------------------- drawing

	private static string Draw( DependencyGraph graph, Dictionary<string, LayoutNode> nodes, List<LayoutLink> links )
	{
		var width = nodes.Values.Max( p => p.X ) + NODE_WIDTH + MARGIN;
		var height = Math.Max( nodes.Values.Max( p => p.Y + p.Height ) + MARGIN, LEGEND_HEIGHT + 2 * MARGIN );

		var sb = new StringBuilder( );
		sb.AppendLine( $"""<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="{F( width )}" height="{F( height )}" viewBox="0 0 {F( width )} {F( height )}" font-family="Inter, 'Segoe UI', system-ui, -apple-system, sans-serif">""" );
		sb.AppendLine( $"<title>Dependency graph – {E( graph.Root.Name )}</title>" );
		sb.AppendLine( STYLE );
		sb.AppendLine( """
		    <defs>
		      <pattern id="grid" width="24" height="24" patternUnits="userSpaceOnUse"><circle cx="1" cy="1" r="1" fill="#262626"/></pattern>
		    """ );
		foreach ( var status in Enum.GetValues<PackageStatus>( ) )
		{
			sb.AppendLine( $"""  <marker id="arrow-{StatusText.Of( status )}" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" fill="{StatusColor( status )}"/></marker>""" );
		}
		sb.AppendLine( "</defs>" );
		sb.AppendLine( """<rect width="100%" height="100%" fill="#141414"/><rect width="100%" height="100%" fill="url(#grid)"/>""" );

		DrawLegend( sb, graph );

		sb.AppendLine( """<g class="edges">""" );
		foreach ( var link in links )
		{
			DrawLink( sb, nodes[link.From], nodes[link.To], link );
		}
		sb.AppendLine( "</g>" );

		sb.AppendLine( """<g class="nodes">""" );
		foreach ( var p in nodes.Values.OrderBy( p => p.Layer ) )
		{
			DrawNode( sb, p, p.Node == graph.Root );
		}
		sb.AppendLine( "</g>" );

		sb.AppendLine( "</svg>" );
		return sb.ToString( );
	}

	private static void DrawLegend( StringBuilder sb, DependencyGraph graph )
	{
		var packages = graph.Nodes.Where( n => n.Kind == NodeKind.Package ).ToList( );
		var projects = graph.Nodes.Count( n => n.Kind == NodeKind.Project );
		sb.AppendLine( $"""<g class="legend" transform="translate({F( MARGIN )},{F( MARGIN )})">""" );
		sb.AppendLine( $"""  <text class="title" y="18">{E( graph.Root.Name )}</text>""" );
		sb.AppendLine( $"""  <text class="subtitle" y="44">{projects} project{( projects == 1 ? "" : "s" )} · {packages.Count} packages · generated {DateTimeOffset.Now:yyyy-MM-dd HH:mm}</text>""" );
		var x = 0.0;
		foreach ( var status in new[ ] { PackageStatus.Vulnerable, PackageStatus.Outdated, PackageStatus.UpToDate, PackageStatus.Unknown } )
		{
			var count = packages.Count( p => p.Status == status );
			if ( status == PackageStatus.Unknown && count == 0 )
			{
				continue;
			}
			var text = $"{count} {StatusText.Of( status )}";
			sb.AppendLine( $"""  <rect x="{F( x )}" y="60" width="12" height="12" rx="3" fill="{StatusColor( status )}"/><text class="subtitle" x="{F( x + 20 )}" y="71">{E( text )}</text>""" );
			x += 40 + TextWidth( text, 13, false );
		}
		sb.AppendLine( "</g>" );
	}

	private static void DrawLink( StringBuilder sb, LayoutNode from, LayoutNode to, LayoutLink link )
	{
		var x1 = from.X + NODE_WIDTH;
		var y1 = from.Y + PORT_Y;
		var x2 = to.X - 2;
		var y2 = to.Y + PORT_Y;
		var dx = Math.Max( 60, ( x2 - x1 ) * 0.5 );
		var status = to.Node.Status;
		var color = StatusColor( status );

		sb.Append( """  <g class="edge">""" );
		sb.Append( $"""<path d="M{F( x1 )},{F( y1 )} C{F( x1 + dx )},{F( y1 )} {F( x2 - dx )},{F( y2 )} {F( x2 )},{F( y2 )}" stroke="{color}" marker-end="url(#arrow-{StatusText.Of( status )})"{( link.Transitive ? " stroke-dasharray=\"5 4\"" : "" )}/>""" );
		if ( link.Label is { } label )
		{
			// Bezier midpoint with symmetric control points.
			sb.Append( $"""<text class="edge-label" x="{F( ( x1 + x2 ) / 2 )}" y="{F( ( y1 + y2 ) / 2 - 4 )}" fill="{color}">{E( Truncate( label, 140, 11, false ) )}</text>""" );
		}
		sb.AppendLine( "</g>" );
	}

	private static void DrawNode( StringBuilder sb, LayoutNode p, bool isRoot )
	{
		var node = p.Node;
		sb.AppendLine( $"""  <g class="node{( isRoot ? " root" : "" )}" transform="translate({F( p.X )},{F( p.Y )})">""" );
		sb.AppendLine( $"""    <title>{E( Tooltip( node ) )}</title>""" );
		sb.AppendLine( $"""    <rect class="card" width="{F( NODE_WIDTH )}" height="{F( p.Height )}" rx="8"/>""" );
		sb.AppendLine( $"""    <rect x="18" y="{F( PORT_Y - 7 )}" width="14" height="14" rx="3" fill="{StatusColor( node.Status )}"/>""" );

		// Badge in the top right corner, name fills the space left of it.
		var badge = node.Kind switch { NodeKind.Solution => "Solution", NodeKind.Project => "Project", _ => "Package" };
		var badgeWidth = TextWidth( badge, 11, false ) + 16;
		var badgeX = NODE_WIDTH - 14 - badgeWidth;
		sb.AppendLine( $"""    <text class="name" x="42" y="{F( PORT_Y + 5 )}">{E( TruncateMiddle( node.Name, badgeX - 42 - 10, 15, true ) )}</text>""" );
		sb.AppendLine( $"""    <rect class="badge" x="{F( badgeX )}" y="{F( PORT_Y - 10 )}" width="{F( badgeWidth )}" height="20" rx="4"/><text class="badge-text" x="{F( badgeX + 8 )}" y="{F( PORT_Y + 4 )}">{badge}</text>""" );
		sb.AppendLine( $"""    <line class="divider" x1="0" x2="{F( NODE_WIDTH )}" y1="{F( HEADER_HEIGHT - 4 )}" y2="{F( HEADER_HEIGHT - 4 )}"/>""" );

		// One line per row: label on the left, value right-aligned.
		var y = HEADER_HEIGHT + 2;
		var valueX = F( NODE_WIDTH - 18 );
		foreach ( var row in p.Rows )
		{
			var label = row.Label.ToUpperInvariant( );
			var baseline = F( y + 16 );
			var valueWidth = NODE_WIDTH - 36 - LabelWidth( label ) - 14;
			sb.AppendLine( $"""    <text class="label" x="18" y="{baseline}">{E( label )}</text>""" );
			if ( row.Advisories is { } advisories )
			{
				// Show as many advisory ids as fit, the rest as "+n".
				var shown = 0;
				var used = 0.0;
				foreach ( var advisory in advisories )
				{
					var width = TextWidth( advisory.Id + ", ", 13, false );
					if ( shown > 0 && used + width + TextWidth( "+9", 13, false ) > valueWidth )
					{
						break;
					}
					used += width;
					shown++;
				}
				var parts = advisories.Take( shown ).Select( a =>
					$"""<a href="{E( a.AdvisoryUrl )}" xlink:href="{E( a.AdvisoryUrl )}" target="_blank"><tspan class="link" fill="{StatusColor( PackageStatus.Vulnerable )}">{E( a.Id )}</tspan></a>""" );
				var rest = shown < advisories.Count ? $", +{advisories.Count - shown}" : "";
				sb.AppendLine( $"""    <text class="value end" x="{valueX}" y="{baseline}">{string.Join( ", ", parts )}{rest}</text>""" );
			}
			else
			{
				var fill = row.Color is null ? "" : $" style=\"fill:{row.Color}\"";
				var text = row.Link is null
					? $"""<text class="value end" x="{valueX}" y="{baseline}"{fill}>{E( Truncate( row.Value, valueWidth, 13, false ) )}</text>"""
					: $"""<a href="{E( row.Link )}" xlink:href="{E( row.Link )}" target="_blank"><text class="value end link" x="{valueX}" y="{baseline}"{fill}>{E( Truncate( row.Value, valueWidth - 16, 13, false ) )} ↗</text></a>""";
				sb.AppendLine( "    " + text );
			}
			y += ROW_HEIGHT;
		}

		sb.AppendLine( $"""    <circle class="port" cx="0" cy="{F( PORT_Y )}" r="4"/><circle class="port" cx="{F( NODE_WIDTH )}" cy="{F( PORT_Y )}" r="4"/>""" );
		sb.AppendLine( "  </g>" );
	}

	private static string Tooltip( DependencyNode node )
	{
		var lines = new List<string> { node.Version is null ? node.Name : $"{node.Name} {node.Version}" };
		lines.Add( $"Status: {StatusText.Of( node.Status )}" + ( node.LatestVersion is null ? "" : $" (latest {node.LatestVersion})" ) );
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

	// ---------------------------------------------------------------- helpers

	private static string StatusColor( PackageStatus status ) => StatusText.Color( status );

	/// <summary>Rough text width estimate (no font metrics available without a renderer).</summary>
	private static double TextWidth( string text, double fontSize, bool bold ) => text.Length * fontSize * ( bold ? 0.6 : 0.55 );

	/// <summary>Labels are 11px, bold, upper case with letter spacing – wider per character than values.</summary>
	private static double LabelWidth( string label ) => label.Length * 11 * 0.7;

	private static string Truncate( string text, double maxWidth, double fontSize, bool bold )
	{
		if ( TextWidth( text, fontSize, bold ) <= maxWidth )
		{
			return text;
		}
		var length = ( int ) ( maxWidth / ( fontSize * ( bold ? 0.6 : 0.55 ) ) ) - 1;
		return text[..Math.Max( 1, length )] + "…";
	}

	/// <summary>Keeps start and end of long names, e.g. "Microsoft.Extensions…Configuration.Json".</summary>
	private static string TruncateMiddle( string text, double maxWidth, double fontSize, bool bold )
	{
		if ( TextWidth( text, fontSize, bold ) <= maxWidth )
		{
			return text;
		}
		var length = ( int ) ( maxWidth / ( fontSize * ( bold ? 0.6 : 0.55 ) ) ) - 1;
		var head = length / 2;
		return text[..head] + "…" + text[^( length - head )..];
	}

	private static string F( double value ) => value.ToString( "0.#", CultureInfo.InvariantCulture );

	private static string E( string text ) => WebUtility.HtmlEncode( text );

	private const string STYLE = """
		<style>
		  .title { font-size: 22px; font-weight: 600; fill: #f2f2f2; }
		  .subtitle { font-size: 13px; fill: #9a9a9a; }
		  .card { fill: #222222; stroke: #3a3a3a; stroke-width: 1.5; }
		  .root .card { stroke: #4b8fe2; stroke-width: 2.5; }
		  .name { font-size: 15px; font-weight: 600; fill: #f0f0f0; }
		  .badge { fill: #333333; stroke: #444444; }
		  .badge-text { font-size: 11px; fill: #cfcfcf; }
		  .divider { stroke: #2f2f2f; }
		  .label { font-size: 11px; font-weight: 600; letter-spacing: .04em; fill: #a0a0a0; }
		  .value { font-size: 13px; fill: #d8d8d8; }
		  .end { text-anchor: end; }
		  .link { cursor: pointer; }
		  a:hover .link, a:hover tspan.link { text-decoration: underline; }
		  .port { fill: #8f86e8; }
		  .edge path { fill: none; stroke-width: 1.4; opacity: .55; }
		  .edge-label { font-size: 11px; text-anchor: middle; paint-order: stroke; stroke: #141414; stroke-width: 4px; stroke-linejoin: round; opacity: .85; }
		</style>
		""";
}