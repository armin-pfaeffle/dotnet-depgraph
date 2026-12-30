using DotNetDependencyGraph.Analysis;
using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Tests;

public class PackageListReaderTests
{
	private static string Report( string package ) => $$"""
		{
		  "projects": [
		    {
		      "path": "App/App.csproj",
		      "frameworks": [ { "framework": "net8.0", "topLevelPackages": [ {{package}} ] } ]
		    }
		  ]
		}
		""";

	[Fact]
	public void Reads_outdated_packages( )
	{
		var report = PackageListReader.Parse( Report( """{ "id": "A", "resolvedVersion": "1.0.0", "latestVersion": "2.0.0" }""" ) );

		Assert.Equal( "2.0.0", report.LatestVersions["a/1.0.0"] );
		Assert.Equal( [Path.GetFullPath( "App/App.csproj" )], report.ProjectPaths );
	}

	[Theory]
	[InlineData( "1.0.0" )]
	[InlineData( "Not found at the sources" )]
	public void Ignores_latest_versions_that_are_no_update( string latest )
	{
		var report = PackageListReader.Parse( Report( $$"""{ "id": "A", "resolvedVersion": "1.0.0", "latestVersion": "{{latest}}" }""" ) );

		Assert.Empty( report.LatestVersions );
	}

	[Fact]
	public void Reads_vulnerabilities_without_duplicates( )
	{
		const string entry = """{ "severity": "High", "advisoryurl": "https://github.com/advisories/GHSA-1" }""";
		var report = PackageListReader.Parse( Report( $$"""{ "id": "A", "resolvedVersion": "1.0.0", "vulnerabilities": [ {{entry}}, {{entry}} ] }""" ) );

		var vulnerability = Assert.Single( report.Vulnerabilities["A/1.0.0"] );
		Assert.Equal( "High", vulnerability.Severity );
		Assert.Equal( "GHSA-1", vulnerability.Id );
	}

	[Fact]
	public void Reads_problems_and_tolerates_missing_projects( )
	{
		var report = PackageListReader.Parse( """{ "problems": [ { "project": "App.csproj", "text": "Feed unavailable" } ] }""" );

		Assert.Equal( ["App.csproj: Feed unavailable"], report.Problems );
		Assert.Empty( report.ProjectPaths );
	}

	[Fact]
	public void Reads_the_queried_sources( )
	{
		var report = PackageListReader.Parse( """{ "sources": [ "https://a/index.json", "C:/feed" ], "projects": [] }""" );

		Assert.Equal( ["https://a/index.json", "C:/feed"], report.Sources );
	}

	[Fact]
	public void Merges_reports( )
	{
		var first = PackageListReader.Parse( Report( """{ "id": "A", "resolvedVersion": "1.0.0", "latestVersion": "2.0.0" }""" ) );
		var second = PackageListReader.Parse( Report( """{ "id": "B", "resolvedVersion": "1.0.0", "latestVersion": "3.0.0" }""" ) );
		second.Vulnerabilities["B/1.0.0"] = [new Vulnerability( "Low", "https://example.org/X" )];

		first.MergeFrom( second );

		Assert.Equal( 2, first.LatestVersions.Count );
		Assert.Single( first.Vulnerabilities["B/1.0.0"] );
		Assert.Single( first.ProjectPaths );
	}
}