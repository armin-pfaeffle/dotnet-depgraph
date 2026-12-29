using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Tests;

public class DependencyGraphTests
{
	[Fact]
	public void Duplicate_edges_are_added_once_per_framework( )
	{
		var graph = TestGraph.Create( );
		var count = graph.Edges.Count;

		TestGraph.Connect( graph, "app", "a" );
		Assert.Equal( count, graph.Edges.Count );

		TestGraph.Connect( graph, "App", "A", "net9.0" );
		Assert.Equal( count + 1, graph.Edges.Count );
	}

	[Fact]
	public void Removing_nodes_removes_their_edges( )
	{
		var graph = TestGraph.Create( );

		graph.RemoveNodes( n => n.Name == "A" );

		Assert.False( graph.TryGetNode( "A", out _ ) );
		Assert.DoesNotContain( graph.Edges, e => e.From == "A" || e.To == "A" );
	}

	[Fact]
	public void The_root_is_never_removed( )
	{
		var graph = TestGraph.Create( );

		graph.RemoveNodes( _ => true );

		Assert.Equal( [graph.Root], graph.Nodes );
	}

	[Fact]
	public void Unreachable_nodes_are_removed( )
	{
		var graph = TestGraph.Create( );
		TestGraph.AddPackage( graph, "Orphan", "1.0.0" );

		graph.RemoveUnreachable( );

		Assert.False( graph.TryGetNode( "Orphan", out _ ) );
		Assert.Equal( 5, graph.Nodes.Count );
	}
}