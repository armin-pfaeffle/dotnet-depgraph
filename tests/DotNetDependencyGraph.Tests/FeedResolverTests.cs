using DotNetDependencyGraph.Analysis;

namespace DotNetDependencyGraph.Tests;

public class FeedResolverTests
{
	[Theory]
	[InlineData( "https://api.nuget.org/v3/index.json", "nuget.org", "https://www.nuget.org/packages/A/1.0.0" )]
	[InlineData( "https://pkgs.dev.azure.com/org/project/_packaging/feed@Local/nuget/v3/index.json", "org/feed", "https://dev.azure.com/org/project/_artifacts/feed/feed/NuGet/A/overview/1.0.0" )]
	[InlineData( "https://pkgs.dev.azure.com/org/_packaging/feed/nuget/v3/index.json", "org/feed", "https://dev.azure.com/org/_artifacts/feed/feed/NuGet/A/overview/1.0.0" )]
	[InlineData( "https://nuget.pkg.github.com/owner/index.json", "github/owner", "https://github.com/owner?tab=packages&q=A" )]
	[InlineData( "https://nuget.example.org/v3/index.json", "nuget.example.org", "https://nuget.example.org/v3/index.json" )]
	public void Describes_known_feeds( string source, string name, string link )
	{
		Assert.Equal( new FeedInfo( source, name, link ), FeedResolver.Describe( "A", "1.0.0", source ) );
	}

	[Fact]
	public void Unknown_source_has_no_feed( )
	{
		Assert.Equal( new FeedInfo( null, null, null ), FeedResolver.Describe( "A", "1.0.0", null ) );
	}

	[Fact]
	public void Reads_the_source_from_the_package_folder( )
	{
		using var directory = new TempDirectory( );
		directory.Write( "some.package/1.0.0/.nupkg.metadata", """{ "source": "https://api.nuget.org/v3/index.json" }""" );

		var feed = new FeedResolver( ).Resolve( "Some.Package", "1.0.0", [directory.Path] );

		Assert.Equal( "nuget.org", feed.Name );
	}
}