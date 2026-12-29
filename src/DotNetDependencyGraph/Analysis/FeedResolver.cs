using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotNetDependencyGraph.Analysis;

internal sealed record FeedInfo( string? Source, string? Name, string? Link );

/// <summary>
/// Determines which feed a package was restored from (via the <c>.nupkg.metadata</c> file NuGet
/// writes into the global packages folder) and builds a link to the package page on that feed.
/// </summary>
internal sealed partial class FeedResolver
{
	private readonly Dictionary<string, FeedInfo> _cache = new( StringComparer.OrdinalIgnoreCase );

	public FeedInfo Resolve( string id, string version, IEnumerable<string> packageFolders )
	{
		var key = $"{id}/{version}";
		if ( _cache.TryGetValue( key, out var cached ) )
		{
			return cached;
		}

		string? source = null;
		foreach ( var folder in packageFolders )
		{
			var metadataFile = Path.Combine( folder, id.ToLowerInvariant( ), version.ToLowerInvariant( ), ".nupkg.metadata" );
			if ( !File.Exists( metadataFile ) )
			{
				continue;
			}
			try
			{
				using var document = JsonDocument.Parse( File.ReadAllText( metadataFile ) );
				if ( document.RootElement.TryGetProperty( "source", out var s ) )
				{
					source = s.GetString( );
				}
			}
			catch ( JsonException )
			{
				// Ignore broken metadata files; the feed is then simply unknown.
			}
			break;
		}

		return _cache[key] = Describe( id, version, source );
	}

	internal static FeedInfo Describe( string id, string version, string? source )
	{
		if ( string.IsNullOrWhiteSpace( source ) )
		{
			return new FeedInfo( null, null, null );
		}

		if ( !Uri.TryCreate( source, UriKind.Absolute, out var uri ) || uri.IsFile )
		{
			var name = Path.GetFileName( source.TrimEnd( '/', '\\' ) );
			return new FeedInfo( source, $"local: {name}", source );
		}

		if ( uri.Host.EndsWith( "nuget.org", StringComparison.OrdinalIgnoreCase ) )
		{
			return new FeedInfo( source, "nuget.org", $"https://www.nuget.org/packages/{id}/{version}" );
		}

		// https://pkgs.dev.azure.com/{org}[/{project}]/_packaging/{feed}/nuget/v3/index.json
		var azure = AzureDevOpsFeed( ).Match( source );
		if ( azure.Success )
		{
			var org = azure.Groups["org"].Value;
			var project = azure.Groups["project"].Success ? azure.Groups["project"].Value + "/" : "";
			var feed = azure.Groups["feed"].Value;
			var feedName = feed.Split( '@' )[0];
			return new FeedInfo( source, $"{org}/{feedName}",
				$"https://dev.azure.com/{org}/{project}_artifacts/feed/{feedName}/NuGet/{id}/overview/{version}" );
		}

		// https://nuget.pkg.github.com/{owner}/index.json
		if ( uri.Host.Equals( "nuget.pkg.github.com", StringComparison.OrdinalIgnoreCase ) )
		{
			var owner = uri.Segments.Length > 1 ? uri.Segments[1].TrimEnd( '/' ) : "";
			return new FeedInfo( source, $"github/{owner}", $"https://github.com/{owner}?tab=packages&q={Uri.EscapeDataString( id )}" );
		}

		return new FeedInfo( source, uri.Host, source );
	}

	[GeneratedRegex( @"^https://pkgs\.dev\.azure\.com/(?<org>[^/]+)/(?:(?<project>[^/_][^/]*)/)?_packaging/(?<feed>[^/]+)/", RegexOptions.IgnoreCase )]
	private static partial Regex AzureDevOpsFeed( );
}