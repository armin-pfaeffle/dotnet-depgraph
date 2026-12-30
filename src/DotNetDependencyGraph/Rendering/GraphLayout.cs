using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Rendering;

internal sealed record LayoutRow( string Label, string Value, string? Color = null, string? Link = null, IReadOnlyList<Vulnerability>? Advisories = null );

internal sealed class LayoutNode( DependencyNode node, List<LayoutRow> rows )
{
	public DependencyNode Node { get; } = node;
	public List<LayoutRow> Rows { get; } = rows;
	public int Layer { get; set; }
	public double Order { get; set; }
	public double X { get; set; }
	public double Y { get; set; }
	public double Width => GraphLayout.NODE_WIDTH;
	public double Height => GraphLayout.HEADER_HEIGHT + Rows.Count * GraphLayout.ROW_HEIGHT + 10;
}

/// <param name="Transitive">Edge between two packages (as opposed to solution/project references).</param>
internal sealed record LayoutLink( string From, string To, string? Label, bool Transitive );

/// <summary>
/// Card positions for the node-editor style graph, shared by the SVG and the HTML (canvas) renderer:
/// layers from left to right (root on the left), every dependency to the right of all of its dependents.
/// </summary>
internal sealed class GraphLayout
{
	public const double NODE_WIDTH = 340;
	public const double HEADER_HEIGHT = 52;
	public const double ROW_HEIGHT = 24;
	public const double PORT_Y = 26;
	public const double COLUMN_GAP = 190;
	public const double NODE_GAP = 36;
	public const double MARGIN = 48;

	private GraphLayout( Dictionary<string, LayoutNode> nodes, List<LayoutLink> links )
	{
		Nodes = nodes;
		Links = links;
		Width = nodes.Values.Max( p => p.X ) + NODE_WIDTH + MARGIN;
		Height = nodes.Values.Max( p => p.Y + p.Height ) + MARGIN;
	}

	public Dictionary<string, LayoutNode> Nodes { get; }
	public List<LayoutLink> Links { get; }
	public double Width { get; }
	public double Height { get; }

	/// <param name="top">Space to keep free above the graph (e.g. for a legend).</param>
	public static GraphLayout Compute( DependencyGraph graph, double top = 0 )
	{
		var links = graph.Edges
			.GroupBy( e => (From: e.From.ToLowerInvariant( ), To: e.To.ToLowerInvariant( )) )
			.Select( g =>
			{
				var first = g.First( );
				var ranges = g.Select( e => e.VersionRange ).Where( r => !string.IsNullOrEmpty( r ) ).Distinct( ).ToList( );
				var transitive = graph.GetNode( first.From ).Kind == NodeKind.Package;
				return new LayoutLink( first.From, first.To, ranges.Count > 0 ? string.Join( ", ", ranges ) : null, transitive );
			} )
			.ToList( );

		var comparer = StringComparer.OrdinalIgnoreCase;
		var children = links.ToLookup( l => l.From, l => l.To, comparer );
		var parents = links.ToLookup( l => l.To, l => l.From, comparer );
		var nodes = graph.Nodes.ToDictionary( n => n.Id, n => new LayoutNode( n, RowsFor( n ) ), comparer );

		// Topological order (DFS from the root, children sorted: projects first, then by name).
		var order = new List<string>( );
		var state = new Dictionary<string, int>( comparer );
		void Visit( string id )
		{
			if ( state.GetValueOrDefault( id ) != 0 )
			{
				return;
			}
			state[id] = 1;
			foreach ( var child in SortedChildren( id ) )
			{
				Visit( child );
			}
			state[id] = 2;
			order.Add( id );
		}
		IEnumerable<string> SortedChildren( string id ) => children[id]
			.Select( c => nodes[c].Node )
			.OrderBy( n => n.Kind == NodeKind.Package )
			.ThenBy( n => n.Name, comparer )
			.Select( n => n.Id );

		Visit( graph.Root.Id );
		foreach ( var id in nodes.Keys.Where( k => state.GetValueOrDefault( k ) == 0 ).ToList( ) )
		{
			Visit( id );
		}
		order.Reverse( );
		var position = order.Select( ( id, index ) => (id, index) ).ToDictionary( x => x.id, x => x.index, comparer );

		// Longest-path layering: every dependency sits to the right of all of its dependents.
		foreach ( var id in order )
		{
			foreach ( var child in children[id] )
			{
				if ( nodes[child].Layer < nodes[id].Layer + 1 && position[child] > position[id] )
				{
					nodes[child].Layer = nodes[id].Layer + 1;
				}
			}
		}

		// Initial order inside a layer: breadth-first discovery, then barycenter sweeps to reduce crossings.
		var discovery = new Dictionary<string, int>( comparer );
		var queue = new Queue<string>( [graph.Root.Id] );
		discovery[graph.Root.Id] = 0;
		while ( queue.TryDequeue( out var id ) )
		{
			foreach ( var child in SortedChildren( id ) )
			{
				if ( discovery.TryAdd( child, discovery.Count ) )
				{
					queue.Enqueue( child );
				}
			}
		}

		var layers = nodes.Values
			.GroupBy( p => p.Layer )
			.OrderBy( g => g.Key )
			.Select( g => g.OrderBy( p => discovery.GetValueOrDefault( p.Node.Id, int.MaxValue ) ).ToList( ) )
			.ToList( );
		foreach ( var layer in layers )
		{
			NormalizeLayer( layer );
		}

		for ( var iteration = 0; iteration < 12; iteration++ )
		{
			var downward = iteration % 2 == 0;
			var sequence = downward ? layers.Skip( 1 ) : layers.AsEnumerable( ).Reverse( ).Skip( 1 );
			foreach ( var layer in sequence )
			{
				foreach ( var p in layer )
				{
					var neighbours = ( downward ? parents[p.Node.Id] : children[p.Node.Id] ).Select( n => nodes[n].Order ).ToList( );
					if ( neighbours.Count > 0 )
					{
						p.Order = neighbours.Average( );
					}
				}
				layer.Sort( ( a, b ) => a.Order.CompareTo( b.Order ) );
				NormalizeLayer( layer );
			}
		}

		// Coordinates: columns are vertically centered against the tallest column.
		var columnHeights = layers.Select( l => l.Sum( p => p.Height ) + ( l.Count - 1 ) * NODE_GAP ).ToList( );
		var maxHeight = columnHeights.Max( );
		for ( var i = 0; i < layers.Count; i++ )
		{
			var y = MARGIN + top + ( maxHeight - columnHeights[i] ) / 2;
			foreach ( var p in layers[i] )
			{
				p.X = MARGIN + i * ( NODE_WIDTH + COLUMN_GAP );
				p.Y = y;
				y += p.Height + NODE_GAP;
			}
		}
		return new GraphLayout( nodes, links );
	}

	private static void NormalizeLayer( List<LayoutNode> layer )
	{
		for ( var i = 0; i < layer.Count; i++ )
		{
			layer[i].Order = ( i + 0.5 ) / layer.Count;
		}
	}

	private static List<LayoutRow> RowsFor( DependencyNode node )
	{
		var rows = new List<LayoutRow>( );
		var status = StatusText.Of( node.Status );
		var color = StatusText.Color( node.Status );
		switch ( node.Kind )
		{
			case NodeKind.Package:
				rows.Add( new LayoutRow( "Version", node.Version ?? "?" ) );
				rows.Add( new LayoutRow( "Feed", node.FeedName ?? "unknown", Link: node.Link ) );
				rows.Add( new LayoutRow( "Status", node.LatestVersion is null ? status : $"{StatusText.WithUpdateLevel( node )} → {node.LatestVersion}", color ) );
				if ( node.Vulnerabilities.Count > 0 )
				{
					var severities = string.Join( ", ", node.Vulnerabilities.Select( v => v.Severity ).Distinct( ) );
					rows.Add( new LayoutRow( $"Advisories · {severities}", "", Advisories: node.Vulnerabilities ) );
				}
				break;
			case NodeKind.Project:
				rows.Add( new LayoutRow( "Version", node.Version ?? "–" ) );
				rows.Add( new LayoutRow( "Frameworks", node.Frameworks.Count > 0 ? string.Join( ", ", node.Frameworks ) : "–" ) );
				rows.Add( new LayoutRow( "Status (dependencies)", status, color ) );
				break;
			default:
				rows.Add( new LayoutRow( "Status (dependencies)", status, color ) );
				break;
		}
		return rows;
	}
}