using DotNetDependencyGraph.Analysis;
using DotNetDependencyGraph.Model;
using DotNetDependencyGraph.Rendering;

namespace DotNetDependencyGraph.Tests;

public class FixPathFinderTests
{
	private readonly Dictionary<string, DependencyNode> _nodes = [ ];

	[Fact]
	public void Finds_the_shortest_way_to_a_transitive_package( )
	{
		var app = Project( "App", ["A"], ["A/1 > B,C", "B/1 > C", "C/1"] );
		MarkVulnerable( "C/1" );

		var fix = Assert.Single( Find( app ) );

		Assert.False( fix.IsDirect );
		Assert.Equal( "A 1 → C 1", FixText.Path( fix ) );
		Assert.Equal( ["App"], fix.Projects.Select( p => p.Name ) );
	}

	[Fact]
	public void Reports_every_direct_reference_that_brings_the_package_in( )
	{
		var app = Project( "App", ["A", "B"], ["A/1 > V", "B/1 > V", "V/1"] );
		MarkVulnerable( "V/1" );

		Assert.Equal( ["A", "B"], Find( app ).Select( f => f.Reference.Name ) );
	}

	[Fact]
	public void A_direct_reference_defines_the_version_so_other_ways_are_ignored( )
	{
		var app = Project( "App", ["A", "V"], ["A/1 > V", "V/1"] );
		MarkVulnerable( "V/1" );

		Assert.True( Assert.Single( Find( app ) ).IsDirect );
	}

	[Fact]
	public void Groups_projects_and_respects_their_resolved_versions( )
	{
		var app = Project( "App", ["A"], ["A/1 > V", "V/1"] );
		var lib = Project( "Lib", ["A"], ["A/1 > V", "V/1"] );
		var patched = Project( "Patched", ["A"], ["A/1 > V", "V/2"] );
		MarkVulnerable( "V/1" );

		Assert.Equal( ["App", "Lib"], Assert.Single( Find( app, lib, patched ) ).Projects.Select( p => p.Name ) );
	}

	[Fact]
	public void Terminates_on_cycles_and_unresolved_dependencies( )
	{
		var app = Project( "App", ["A", "Missing"], ["A/1 > B,Unresolved", "B/1 > A"] );
		MarkVulnerable( "B/1" );

		Assert.Single( Find( app ) );
	}

	[Theory]
	[InlineData( "2", "3", true, "Update A to 2 in App, or reference V 3 there directly" )]
	[InlineData( "2", null, true, "Update A to 2 in App" )]
	[InlineData( null, "3", true, "Reference V 3 directly in App (A has no newer version)" )]
	[InlineData( null, null, true, "No newer version of A or V available, used in App" )]
	[InlineData( null, null, false, "Update A in App, or reference a newer V there directly" )]
	public void Suggests_what_is_available( string? latestReference, string? latestVulnerable, bool updatesChecked, string expected )
	{
		var app = Project( "App", ["A"], ["A/1 > V", "V/1"] );
		MarkVulnerable( "V/1" );
		var fix = Assert.Single( Find( app ) );
		fix.Reference.LatestVersion = latestReference;
		fix.Vulnerable.LatestVersion = latestVulnerable;

		Assert.Equal( expected, FixText.Suggestion( fix, updatesChecked ) );
	}

	private List<FixPath> Find( params (DependencyNode, AssetsFramework)[ ] projects ) =>
		FixPathFinder.Find( projects, p => _nodes[$"{p.Id}/{p.Version}"] );

	private void MarkVulnerable( string key ) => _nodes[key].Vulnerabilities.Add( new Vulnerability( "High", "https://example.org/GHSA-1" ) );

	/// <summary>Packages are written as "Id/Version > Dependency,Dependency".</summary>
	private (DependencyNode, AssetsFramework) Project( string name, string[ ] references, string[ ] packages )
	{
		var framework = new AssetsFramework { Alias = "net8.0" };
		framework.PackageReferences.AddRange( references.Select( r => new AssetsDependency( r, null ) ) );
		foreach ( var package in packages )
		{
			var parts = package.Split( " > " );
			var id = parts[0].Split( '/' );
			var dependencies = parts.Length > 1 ? parts[1].Split( ',' ).Select( d => new AssetsDependency( d, null ) ).ToList( ) : [ ];
			framework.Packages[id[0]] = new AssetsPackage( id[0], id[1], dependencies );
			_nodes.TryAdd( parts[0], new DependencyNode { Id = parts[0], Kind = NodeKind.Package, Name = id[0], Version = id[1] } );
		}
		return (new DependencyNode { Id = name, Kind = NodeKind.Project, Name = name }, framework);
	}
}