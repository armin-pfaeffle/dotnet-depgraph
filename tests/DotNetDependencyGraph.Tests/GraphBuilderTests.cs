using DotNetDependencyGraph.Analysis;
using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Tests;

public class GraphBuilderTests
{
	[Fact]
	public void Vulnerable_wins_over_outdated( )
	{
		var graph = TestGraph.Create( );
		var outdated = new PackageListReport( );
		outdated.LatestVersions["A/1.0.0"] = "1.1.0";
		outdated.LatestVersions["B/2.0.0"] = "3.0.0";
		var vulnerable = new PackageListReport( );
		vulnerable.Vulnerabilities["B/2.0.0"] = [new Vulnerability( "High", "https://example.org/GHSA-1" )];

		GraphBuilder.ApplyStatus( graph, outdated, vulnerable );

		Assert.Equal( PackageStatus.Outdated, graph.GetNode( "A" ).Status );
		Assert.Equal( PackageStatus.Vulnerable, graph.GetNode( "B" ).Status );
		Assert.Equal( "3.0.0", graph.GetNode( "B" ).LatestVersion );
	}

	[Fact]
	public void Packages_are_up_to_date_only_if_they_were_checked( )
	{
		var graph = TestGraph.Create( );

		GraphBuilder.ApplyStatus( graph, null, new PackageListReport( ) );
		Assert.Equal( PackageStatus.Unknown, graph.GetNode( "A" ).Status );

		GraphBuilder.ApplyStatus( graph, new PackageListReport( ), null );
		Assert.Equal( PackageStatus.UpToDate, graph.GetNode( "A" ).Status );
	}

	[Fact]
	public void Packages_are_not_up_to_date_without_vulnerability_data( )
	{
		var graph = TestGraph.Create( );
		graph.VulnerabilityCheck = VulnerabilityCheck.NoData;
		var outdated = new PackageListReport( );
		outdated.LatestVersions["B/2.0.0"] = "3.0.0";

		GraphBuilder.ApplyStatus( graph, outdated, new PackageListReport( ) );

		Assert.Equal( PackageStatus.Unknown, graph.GetNode( "A" ).Status );
		Assert.Equal( PackageStatus.Outdated, graph.GetNode( "B" ).Status );
	}

	[Fact]
	public void Projects_and_solution_get_the_worst_status_but_packages_keep_their_own( )
	{
		var graph = TestGraph.Create( );
		graph.GetNode( "A" ).Status = PackageStatus.UpToDate;
		graph.GetNode( "B" ).Status = PackageStatus.Vulnerable;

		GraphBuilder.AggregateStatus( graph );

		Assert.Equal( PackageStatus.Vulnerable, graph.Root.Status );
		Assert.Equal( PackageStatus.Vulnerable, graph.GetNode( "App" ).Status );
		Assert.Equal( PackageStatus.Vulnerable, graph.GetNode( "Lib" ).Status );
		Assert.Equal( PackageStatus.UpToDate, graph.GetNode( "A" ).Status );
	}

	[Fact]
	public void Exclude_matches_wildcards_and_drops_packages_that_become_unreachable( )
	{
		var graph = TestGraph.Create( );
		TestGraph.AddPackage( graph, "Microsoft.X", "1.0.0" );
		TestGraph.AddPackage( graph, "OnlyBelowX", "1.0.0" );
		TestGraph.Connect( graph, "App", "Microsoft.X" );
		TestGraph.Connect( graph, "Microsoft.X", "OnlyBelowX" );

		GraphBuilder.ApplyFilters( graph, new GraphOptions { TargetPath = "x", Excludes = ["microsoft.*"] } );

		Assert.Equal( ["A", "App", "B", "Lib", "Sample.slnx"], graph.Nodes.Select( n => n.Name ).Order( StringComparer.Ordinal ) );
	}

	[Fact]
	public void Max_depth_counts_from_the_nearest_project( )
	{
		var graph = TestGraph.Create( );
		TestGraph.AddPackage( graph, "C", "1.0.0" );
		TestGraph.Connect( graph, "B", "C" );

		GraphBuilder.ApplyFilters( graph, new GraphOptions { TargetPath = "x", MaxDepth = 1 } );

		// B is transitive for App, but a direct reference of Lib.
		Assert.True( graph.TryGetNode( "B", out _ ) );
		Assert.False( graph.TryGetNode( "C", out _ ) );
	}

	/// <summary>Runs the real dotnet CLI; works offline because the projects have no packages.</summary>
	[Fact]
	public async Task Builds_the_graph_of_a_real_solution( )
	{
		const string project = """
			<Project Sdk="Microsoft.NET.Sdk">
			  <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
			  <ItemGroup>{0}</ItemGroup>
			</Project>
			""";
		using var directory = new TempDirectory( );
		var lib = directory.Write( "Lib/Lib.csproj", project.Replace( "{0}", "" ) );
		var app = directory.Write( "App/App.csproj", project.Replace( "{0}", """<ProjectReference Include="../Lib/Lib.csproj" />""" ) );
		var solution = directory.Write( "Sample.slnx", """<Solution><Project Path="App/App.csproj" /><Project Path="Lib/Lib.csproj" /></Solution>""" );

		var graph = await new GraphBuilder( _ => { } ).BuildAsync(
			new GraphOptions { TargetPath = solution, CheckOutdated = false, CheckVulnerable = false }, TestContext.Current.CancellationToken );

		Assert.Equal( NodeKind.Solution, graph.Root.Kind );
		// The solution links to App only, because Lib is already referenced by App.
		Assert.Equal( [(graph.Root.Id, app), (app, lib)], graph.Edges.Select( e => (e.From, e.To) ).OrderBy( e => e.To == lib ) );
	}
}