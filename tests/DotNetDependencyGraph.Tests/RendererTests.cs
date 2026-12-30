using DotNetDependencyGraph.Model;
using DotNetDependencyGraph.Rendering;
using System.Text.Json;
using System.Xml.Linq;

namespace DotNetDependencyGraph.Tests;

public class RendererTests
{
	private static DependencyGraph CreateGraph( )
	{
		var graph = TestGraph.Create( );
		graph.GetNode( "A" ).Status = PackageStatus.Outdated;
		graph.GetNode( "A" ).LatestVersion = "1.1.0";
		graph.GetNode( "B" ).Status = PackageStatus.Vulnerable;
		graph.GetNode( "B" ).Vulnerabilities.Add( new Vulnerability( "High", "https://example.org/GHSA-1" ) );
		return graph;
	}

	[Fact]
	public void Json_contains_summary_nodes_and_edges( )
	{
		using var document = JsonDocument.Parse( JsonRenderer.Render( CreateGraph( ) ) );
		var root = document.RootElement;

		Assert.Equal( 2, root.GetProperty( "summary" ).GetProperty( "packages" ).GetInt32( ) );
		Assert.Equal( 1, root.GetProperty( "summary" ).GetProperty( "vulnerable" ).GetInt32( ) );
		Assert.Equal( 1, root.GetProperty( "summary" ).GetProperty( "outdated" ).GetInt32( ) );
		Assert.Equal( 5, root.GetProperty( "nodes" ).GetArrayLength( ) );
		Assert.Equal( 5, root.GetProperty( "edges" ).GetArrayLength( ) );

		var package = root.GetProperty( "nodes" ).EnumerateArray( ).Single( n => n.GetProperty( "name" ).GetString( ) == "B" );
		Assert.Equal( "vulnerable", package.GetProperty( "status" ).GetString( ) );
		Assert.Equal( "GHSA-1", package.GetProperty( "vulnerabilities" )[0].GetProperty( "id" ).GetString( ) );
	}

	[Fact]
	public void Table_shows_the_tree_and_the_summary_without_escape_codes( )
	{
		var table = new TreeTableRenderer( new TreeTableOptions( ) ).Render( CreateGraph( ) );

		Assert.DoesNotContain( "\u001b", table, StringComparison.Ordinal );
		Assert.Contains( "Sample.slnx", table );
		Assert.Contains( "2 packages: 1 vulnerable, 1 outdated, 0 up-to-date", table );
		Assert.Contains( "GHSA-1", table );
	}

	[Fact]
	public void Table_summary_mentions_unchecked_packages( )
	{
		var table = new TreeTableRenderer( new TreeTableOptions( ) ).Render( TestGraph.Create( ) );

		Assert.Contains( "0 up-to-date, 2 unknown", table );
	}

	[Fact]
	public void Table_explains_how_to_fix_and_lists_direct_updates( )
	{
		var graph = CreateGraph( );
		var fix = new FixPath( [graph.GetNode( "A" ), graph.GetNode( "B" )] );
		fix.Projects.Add( graph.GetNode( "App" ) );
		graph.FixPaths.Add( fix );
		graph.GetNode( "A" ).IsDirect = true;
		graph.GetNode( "B" ).LatestVersion = "3.0.0";

		var table = new TreeTableRenderer( new TreeTableOptions( ) ).Render( graph );

		Assert.Contains( "outdated (minor)", table );
		Assert.Contains( "via A 1.0.0 → B 2.0.0", table );
		Assert.Contains( "→ Update A to 1.1.0 in App, or reference B 3.0.0 there directly", table );
		Assert.Contains( "minor  A  1.0.0 → 1.1.0  App", table );
		Assert.Contains( "plus 1 transitive", table );
	}

	[Fact]
	public void Table_terminates_on_cycles( )
	{
		var graph = CreateGraph( );
		TestGraph.Connect( graph, "B", "A" );

		Assert.Contains( "(*)", new TreeTableRenderer( new TreeTableOptions( ) ).Render( graph ) );
	}

	[Fact]
	public void Svg_is_well_formed_static_and_escapes_names( )
	{
		var graph = CreateGraph( );
		TestGraph.AddPackage( graph, "<x>&\"", "1.0.0" );
		TestGraph.Connect( graph, "App", "<x>&\"" );

		var svg = XDocument.Parse( SvgRenderer.Render( graph ) );

		Assert.Equal( "svg", svg.Root!.Name.LocalName );
		Assert.DoesNotContain( svg.Descendants( ), e => e.Name.LocalName == "script" );
		Assert.Equal( 6, svg.Descendants( ).Count( e => ( string? ) e.Attribute( "class" ) == "card" ) );
	}

	[Fact]
	public void Html_embeds_the_graph_and_cannot_be_broken_by_names( )
	{
		var graph = CreateGraph( );
		TestGraph.AddPackage( graph, "</script><script>alert(1)", "1.0.0" );
		TestGraph.Connect( graph, "App", "</script><script>alert(1)" );

		var html = HtmlRenderer.Render( graph );

		Assert.DoesNotContain( "{{", html );
		Assert.DoesNotContain( "<script>alert(1)", html );
		Assert.Contains( "<canvas", html );
	}

	[Fact]
	public void Layout_places_dependencies_right_of_their_consumers_without_overlaps( )
	{
		var graph = CreateGraph( );
		var nodes = GraphLayout.Compute( graph ).Nodes;

		Assert.All( graph.Edges, e => Assert.True( nodes[e.From].X < nodes[e.To].X, $"{e.From} -> {e.To}" ) );
		Assert.All( nodes.Values.GroupBy( n => n.X ), column =>
		{
			var sorted = column.OrderBy( n => n.Y ).ToList( );
			Assert.All( sorted.Zip( sorted.Skip( 1 ) ), pair => Assert.True( pair.First.Y + pair.First.Height <= pair.Second.Y ) );
		} );
	}
}