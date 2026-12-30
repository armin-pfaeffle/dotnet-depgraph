using DotNetDependencyGraph.Model;
using System.Text;

namespace DotNetDependencyGraph.Rendering;

internal sealed class TreeTableOptions
{
	public bool UseColor { get; init; }
	public bool UseHyperlinks { get; init; }
	public bool ShowUrls { get; init; }
}

/// <summary>Renders the graph as a tree list: a table whose first column is an indented tree.</summary>
internal sealed class TreeTableRenderer( TreeTableOptions options )
{
	private const string REPEATED_MARKER = " (*)";

	private sealed record Row( string Prefix, string Name, string? Suffix, DependencyNode? Node, bool Repeated );

	public string Render( DependencyGraph graph )
	{
		var rows = new List<Row>( );
		var expanded = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		var outgoing = graph.Edges.ToLookup( e => e.From, StringComparer.OrdinalIgnoreCase );

		rows.Add( new Row( "", graph.Root.Name, FrameworkSuffix( graph.Root ), graph.Root, false ) );
		expanded.Add( graph.Root.Id );
		AddChildren( graph, outgoing, graph.Root, null, "", rows, expanded );

		return Format( graph, rows );
	}

	private void AddChildren(
		DependencyGraph graph, ILookup<string, DependencyEdge> outgoing, DependencyNode node, string? framework,
		string indent, List<Row> rows, HashSet<string> expanded )
	{
		var edges = outgoing[node.Id].ToList( );

		// A project gets its own framework context; with several frameworks we insert a row per framework.
		if ( node.Kind == NodeKind.Project )
		{
			var frameworks = edges.Select( e => e.Framework ).Distinct( ).ToList( );
			if ( node.Frameworks.Count > 1 )
			{
				for ( var i = 0; i < node.Frameworks.Count; i++ )
				{
					var tfm = node.Frameworks[i];
					var last = i == node.Frameworks.Count - 1;
					rows.Add( new Row( indent + ( last ? "└─ " : "├─ " ), tfm, null, null, false ) );
					AddEdges( graph, outgoing, edges.Where( e => e.Framework == tfm ), tfm, indent + ( last ? "   " : "│  " ), rows, expanded );
				}
				return;
			}
			framework = node.Frameworks.FirstOrDefault( ) ?? frameworks.FirstOrDefault( );
		}

		AddEdges( graph, outgoing, edges.Where( e => framework is null || e.Framework == framework || e.Framework == "" ), framework, indent, rows, expanded );
	}

	private void AddEdges(
		DependencyGraph graph, ILookup<string, DependencyEdge> outgoing, IEnumerable<DependencyEdge> edges, string? framework,
		string indent, List<Row> rows, HashSet<string> expanded )
	{
		var children = edges
			.Select( e => graph.GetNode( e.To ) )
			.DistinctBy( n => n.Id )
			.OrderBy( n => n.Kind == NodeKind.Package )
			.ThenBy( n => n.Name, StringComparer.OrdinalIgnoreCase )
			.ToList( );

		for ( var i = 0; i < children.Count; i++ )
		{
			var child = children[i];
			var last = i == children.Count - 1;
			var key = $"{child.Id}|{( child.Kind == NodeKind.Package ? framework : "" )}";
			var hasChildren = outgoing[child.Id].Any( );
			var repeated = hasChildren && !expanded.Add( key );

			rows.Add( new Row( indent + ( last ? "└─ " : "├─ " ), child.Name, FrameworkSuffix( child ), child, repeated ) );
			if ( !repeated )
			{
				AddChildren( graph, outgoing, child, framework, indent + ( last ? "   " : "│  " ), rows, expanded );
			}
		}
	}

	private static string? FrameworkSuffix( DependencyNode node ) =>
		node.Kind == NodeKind.Project && node.Frameworks.Count == 1 ? $" [{node.Frameworks[0]}]" : null;

	private string Format( DependencyGraph graph, List<Row> rows )
	{
		var headers = new List<string> { "Name", "Version", "Latest", "Status", "Feed" };
		if ( options.ShowUrls )
		{
			headers.Add( "Link" );
		}

		var cells = rows.Select( r => Cells( r ).ToArray( ) ).ToList( );
		var widths = headers.Select( ( h, i ) => Math.Max( h.Length, cells.Count == 0 ? 0 : cells.Max( c => c[i].Length ) ) ).ToArray( );

		var sb = new StringBuilder( );
		sb.AppendLine( Style( string.Join( "  ", headers.Select( ( h, i ) => h.PadRight( widths[i] ) ) ).TrimEnd( ), "1" ) );
		sb.AppendLine( Style( string.Join( "  ", widths.Select( w => new string( '─', w ) ) ), "2" ) );

		for ( var r = 0; r < rows.Count; r++ )
		{
			var row = rows[r];
			var c = cells[r];
			var line = new StringBuilder( );

			// Name column: tree prefix dimmed, name (bold for projects/solution), framework suffix dimmed.
			var nameStyle = row.Node is null ? "2" : row.Node.Kind == NodeKind.Package ? null : "1";
			line.Append( Style( row.Prefix, "2" ) )
				.Append( Style( row.Name, nameStyle ) )
				.Append( Style( row.Suffix ?? "", "2" ) )
				.Append( Style( row.Repeated ? REPEATED_MARKER : "", "2" ) )
				.Append( new string( ' ', widths[0] - c[0].Length ) ).Append( "  " );

			line.Append( c[1].PadRight( widths[1] ) ).Append( "  " );
			line.Append( Style( c[2].PadRight( widths[2] ), "33" ) ).Append( "  " );
			line.Append( Style( c[3].PadRight( widths[3] ), row.Node is null ? null : StatusColor( row.Node.Status ) ) ).Append( "  " );

			var feed = c[4];
			var feedText = options.UseHyperlinks && row.Node?.Link is { } link && feed.Length > 0
				? $"\u001b]8;;{link}\u001b\\{feed}\u001b]8;;\u001b\\"
				: feed;
			line.Append( feedText ).Append( new string( ' ', widths[4] - feed.Length ) );

			if ( options.ShowUrls )
			{
				line.Append( "  " ).Append( Style( c[5], "2" ) );
			}
			sb.AppendLine( line.ToString( ).TrimEnd( ) );
		}

		if ( rows.Any( r => r.Repeated ) )
		{
			sb.AppendLine( );
			sb.AppendLine( Style( "(*) dependencies already listed above", "2" ) );
		}

		var packages = rows.Select( r => r.Node ).OfType<DependencyNode>( ).Where( n => n.Kind == NodeKind.Package ).DistinctBy( n => n.Id ).ToList( );
		sb.AppendLine( );
		sb.Append( $"{packages.Count} packages: " );
		sb.Append( Style( $"{packages.Count( p => p.Status == PackageStatus.Vulnerable )} vulnerable", "31" ) ).Append( ", " );
		sb.Append( Style( $"{packages.Count( p => p.Status == PackageStatus.Outdated )} outdated", "33" ) ).Append( ", " );
		sb.Append( Style( $"{packages.Count( p => p.Status == PackageStatus.UpToDate )} up-to-date", "32" ) );
		var unknown = packages.Count( p => p.Status == PackageStatus.Unknown );
		sb.AppendLine( unknown > 0 ? $", {unknown} unknown" : "" );

		var vulnerable = packages.Where( p => p.Vulnerabilities.Count > 0 ).ToList( );
		if ( vulnerable.Count > 0 )
		{
			sb.AppendLine( );
			sb.AppendLine( Style( "Vulnerabilities", "1" ) );
			foreach ( var package in vulnerable )
			{
				foreach ( var vulnerability in package.Vulnerabilities )
				{
					sb.AppendLine( $"  {Style( "●", "31" )} {package.Name} {package.Version}  {vulnerability.Severity,-8}  {vulnerability.AdvisoryUrl}" );
				}
				foreach ( var fix in graph.FixPaths.Where( f => f.Vulnerable == package ) )
				{
					if ( !fix.IsDirect )
					{
						sb.AppendLine( Style( $"      via {FixText.Path( fix )}", "2" ) );
					}
					sb.AppendLine( $"      → {FixText.Suggestion( fix, graph.UpdatesChecked )}" );
				}
			}
		}
		AppendUpdates( sb, graph, packages );
		return sb.ToString( );
	}

	/// <summary>Lists the updates that can be made directly, smallest step first. Transitive packages follow them.</summary>
	private void AppendUpdates( StringBuilder sb, DependencyGraph graph, List<DependencyNode> packages )
	{
		var updates = packages.Where( p => p.UpdateLevel != UpdateLevel.None ).ToList( );
		var direct = updates.Where( p => p.IsDirect ).OrderBy( p => p.UpdateLevel ).ThenBy( p => p.Name, StringComparer.OrdinalIgnoreCase ).ToList( );
		if ( updates.Count == 0 )
		{
			return;
		}

		sb.AppendLine( );
		sb.AppendLine( Style( "Updates of direct references", "1" ) );
		var nameWidth = direct.Select( p => p.Name.Length ).DefaultIfEmpty( ).Max( );
		var versionWidth = direct.Select( p => p.Version!.Length + p.LatestVersion!.Length + 3 ).DefaultIfEmpty( ).Max( );
		foreach ( var package in direct )
		{
			var projects = graph.Edges.Where( e => string.Equals( e.To, package.Id, StringComparison.OrdinalIgnoreCase ) )
				.Select( e => graph.GetNode( e.From ) ).Where( n => n.Kind == NodeKind.Project ).Select( n => n.Name ).Distinct( );
			sb.AppendLine( $"  {StatusText.Of( package.UpdateLevel ),-5}  {package.Name.PadRight( nameWidth )}  "
				+ $"{$"{package.Version} → {package.LatestVersion}".PadRight( versionWidth )}  {Style( string.Join( ", ", projects ), "2" )}" );
		}
		if ( direct.Count < updates.Count )
		{
			sb.AppendLine( Style( $"  plus {updates.Count - direct.Count} transitive packages, which usually follow their direct reference", "2" ) );
		}
	}

	private IEnumerable<string> Cells( Row row )
	{
		var node = row.Node;
		yield return row.Prefix + row.Name + ( row.Suffix ?? "" ) + ( row.Repeated ? REPEATED_MARKER : "" );
		yield return node?.Version ?? "";
		yield return node?.LatestVersion ?? "";
		yield return node is null ? "" : "● " + StatusText.WithUpdateLevel( node );
		yield return node?.FeedName ?? "";
		if ( options.ShowUrls )
		{
			yield return node?.Link ?? "";
		}
	}

	private static string? StatusColor( PackageStatus status ) => status switch
	{
		PackageStatus.Vulnerable => "31",
		PackageStatus.Outdated => "33",
		PackageStatus.UpToDate => "32",
		_ => "2",
	};

	private string Style( string text, string? sgr ) =>
		options.UseColor && sgr is not null && text.Length > 0 ? $"\u001b[{sgr}m{text}\u001b[0m" : text;
}