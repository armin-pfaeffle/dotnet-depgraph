using DotNetDependencyGraph.Model;
using System.Text.Json;

namespace DotNetDependencyGraph.Analysis;

internal enum PackageListMode
{
	Plain,
	Outdated,
	Vulnerable,
}

/// <summary>Result of <c>dotnet package list --include-transitive --format json</c>.</summary>
internal sealed class PackageListReport
{
	public List<string> ProjectPaths { get; } = [ ];

	/// <summary>Package sources that were queried.</summary>
	public List<string> Sources { get; } = [ ];

	/// <summary>Latest available version, keyed by <see cref="Key"/>. Only contains outdated packages.</summary>
	public Dictionary<string, string> LatestVersions { get; } = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Known vulnerabilities, keyed by <see cref="Key"/>.</summary>
	public Dictionary<string, List<Vulnerability>> Vulnerabilities { get; } = new( StringComparer.OrdinalIgnoreCase );

	public List<string> Problems { get; } = [ ];

	public static string Key( string id, string version ) => $"{id}/{version}";

	public void MergeFrom( PackageListReport other )
	{
		ProjectPaths.AddRange( other.ProjectPaths.Except( ProjectPaths, StringComparer.OrdinalIgnoreCase ) );
		Sources.AddRange( other.Sources.Except( Sources, StringComparer.OrdinalIgnoreCase ) );
		foreach ( var (key, latest) in other.LatestVersions )
		{
			LatestVersions.TryAdd( key, latest );
		}
		foreach ( var (key, vulnerabilities) in other.Vulnerabilities )
		{
			var list = Vulnerabilities.TryGetValue( key, out var existing ) ? existing : Vulnerabilities[key] = [ ];
			list.AddRange( vulnerabilities.Except( list ) );
		}
		Problems.AddRange( other.Problems.Except( Problems ) );
	}
}

internal static class PackageListReader
{
	public static async Task<PackageListReport> RunAsync(
		string targetPath, PackageListMode mode, bool includePrerelease, CancellationToken cancellationToken, string? source = null )
	{
		var options = new List<string> { "--include-transitive", "--format", "json", "--no-restore" };
		switch ( mode )
		{
			case PackageListMode.Outdated:
				options.Add( "--outdated" );
				if ( includePrerelease )
				{
					options.Add( "--include-prerelease" );
				}
				break;
			case PackageListMode.Vulnerable:
				options.Add( "--vulnerable" );
				break;
		}

		if ( source is not null )
		{
			options.AddRange( ["--source", source] );
		}

		var workingDirectory = System.IO.Path.GetDirectoryName( targetPath )!;

		// .NET 10+: "dotnet package list --project <path>", older SDKs: "dotnet list <path> package".
		var result = await DotNetCli.RunAsync( ["package", "list", "--project", targetPath, .. options], workingDirectory, cancellationToken );
		if ( !result.StandardOutput.TrimStart( ).StartsWith( '{' ) )
		{
			result = await DotNetCli.RunAsync( ["list", targetPath, "package", .. options], workingDirectory, cancellationToken );
		}

		var json = result.StandardOutput;
		var start = json.IndexOf( '{' );
		if ( start < 0 )
		{
			throw new InvalidOperationException(
				$"'dotnet package list' ({mode}) failed with exit code {result.ExitCode}:{Environment.NewLine}{result.StandardError}{result.StandardOutput}".TrimEnd( ) );
		}

		return Parse( json[start..] );
	}

	public static PackageListReport Parse( string json )
	{
		var report = new PackageListReport( );
		using var document = JsonDocument.Parse( json );
		var root = document.RootElement;

		if ( root.TryGetProperty( "problems", out var problems ) )
		{
			foreach ( var problem in problems.EnumerateArray( ) )
			{
				var text = problem.TryGetProperty( "text", out var t ) ? t.GetString( ) : problem.ToString( );
				var project = problem.TryGetProperty( "project", out var p ) ? p.GetString( ) : null;
				report.Problems.Add( project is null ? text ?? "" : $"{project}: {text}" );
			}
		}

		if ( root.TryGetProperty( "sources", out var sources ) )
		{
			report.Sources.AddRange( sources.EnumerateArray( ).Select( s => s.GetString( ) ).OfType<string>( ) );
		}

		if ( !root.TryGetProperty( "projects", out var projects ) )
		{
			return report;
		}

		foreach ( var project in projects.EnumerateArray( ) )
		{
			if ( project.TryGetProperty( "path", out var path ) && path.GetString( ) is { } projectPath )
			{
				report.ProjectPaths.Add( System.IO.Path.GetFullPath( projectPath ) );
			}
			if ( !project.TryGetProperty( "frameworks", out var frameworks ) )
			{
				continue;
			}
			foreach ( var framework in frameworks.EnumerateArray( ) )
			{
				foreach ( var listName in new[ ] { "topLevelPackages", "transitivePackages" } )
				{
					if ( !framework.TryGetProperty( listName, out var packages ) )
					{
						continue;
					}
					foreach ( var package in packages.EnumerateArray( ) )
					{
						ReadPackage( package, report );
					}
				}
			}
		}
		return report;
	}

	private static void ReadPackage( JsonElement package, PackageListReport report )
	{
		var id = package.GetProperty( "id" ).GetString( )!;
		if ( !package.TryGetProperty( "resolvedVersion", out var resolved ) || resolved.GetString( ) is not { } version )
		{
			return;
		}
		var key = PackageListReport.Key( id, version );

		if ( package.TryGetProperty( "latestVersion", out var latest ) && latest.GetString( ) is { } latestVersion
			&& !string.Equals( latestVersion, version, StringComparison.OrdinalIgnoreCase )
			&& !latestVersion.StartsWith( "Not found", StringComparison.OrdinalIgnoreCase ) )
		{
			report.LatestVersions[key] = latestVersion;
		}

		if ( package.TryGetProperty( "vulnerabilities", out var vulnerabilities ) )
		{
			var list = report.Vulnerabilities.TryGetValue( key, out var existing ) ? existing : report.Vulnerabilities[key] = [ ];
			foreach ( var vulnerability in vulnerabilities.EnumerateArray( ) )
			{
				var entry = new Vulnerability(
					vulnerability.TryGetProperty( "severity", out var s ) ? s.GetString( ) ?? "Unknown" : "Unknown",
					vulnerability.TryGetProperty( "advisoryurl", out var u ) ? u.GetString( ) ?? "" : "" );
				if ( !list.Contains( entry ) )
				{
					list.Add( entry );
				}
			}
		}
	}
}