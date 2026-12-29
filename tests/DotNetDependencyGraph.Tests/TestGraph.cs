using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Tests;

/// <summary>Builds small graphs: Sample.slnx → App → Lib, App → A → B, Lib → B.</summary>
internal static class TestGraph
{
	public static DependencyGraph Create( )
	{
		var graph = new DependencyGraph( new DependencyNode { Id = "solution", Kind = NodeKind.Solution, Name = "Sample.slnx" } );
		AddProject( graph, "App" );
		AddProject( graph, "Lib" );
		AddPackage( graph, "A", "1.0.0" );
		AddPackage( graph, "B", "2.0.0" );
		Connect( graph, "solution", "App", "" );
		Connect( graph, "App", "Lib" );
		Connect( graph, "App", "A" );
		Connect( graph, "A", "B" );
		Connect( graph, "Lib", "B" );
		return graph;
	}

	public static DependencyNode AddPackage( DependencyGraph graph, string name, string version ) =>
		graph.GetOrAdd( name, ( ) => new DependencyNode { Id = name, Kind = NodeKind.Package, Name = name, Version = version } );

	public static void Connect( DependencyGraph graph, string from, string to, string framework = "net8.0" ) =>
		graph.AddEdge( new DependencyEdge( from, to, framework, null ) );

	private static void AddProject( DependencyGraph graph, string name ) =>
		graph.GetOrAdd( name, ( ) => new DependencyNode { Id = name, Kind = NodeKind.Project, Name = name } ).Frameworks.Add( "net8.0" );
}