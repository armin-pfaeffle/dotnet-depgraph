using System.Text.Json;

namespace DotNetDependencyGraph.Analysis;

internal sealed record AssetsDependency( string Id, string? VersionRange );

internal sealed record AssetsPackage( string Id, string Version, IReadOnlyList<AssetsDependency> Dependencies );

internal sealed class AssetsFramework
{
	public required string Alias { get; init; }
	public List<AssetsDependency> PackageReferences { get; } = [ ];
	public List<string> ProjectReferences { get; } = [ ];

	/// <summary>All packages resolved for this framework (direct and transitive), keyed by id.</summary>
	public Dictionary<string, AssetsPackage> Packages { get; } = new( StringComparer.OrdinalIgnoreCase );
}

/// <summary>Minimal reader for NuGet's <c>obj/project.assets.json</c>, which contains the full resolved dependency graph.</summary>
internal sealed class AssetsFile
{
	public required string ProjectPath { get; init; }
	public required string ProjectName { get; init; }
	public string? Version { get; init; }
	public List<string> PackageFolders { get; } = [ ];
	public List<AssetsFramework> Frameworks { get; } = [ ];

	public static async Task<AssetsFile> LoadAsync( string projectPath, CancellationToken cancellationToken )
	{
		var assetsPath = await LocateAsync( projectPath, cancellationToken )
			?? throw new FileNotFoundException(
				$"No project.assets.json found for '{projectPath}'. Run 'dotnet restore' first (or omit --no-restore)." );

		await using var stream = File.OpenRead( assetsPath );
		using var document = await JsonDocument.ParseAsync( stream, cancellationToken: cancellationToken );
		return Parse( document.RootElement, projectPath );
	}

	private static async Task<string?> LocateAsync( string projectPath, CancellationToken cancellationToken )
	{
		var defaultPath = Path.Combine( Path.GetDirectoryName( projectPath )!, "obj", "project.assets.json" );
		if ( File.Exists( defaultPath ) )
		{
			return defaultPath;
		}

		// Custom BaseIntermediateOutputPath / artifacts output: ask MSBuild.
		var result = await DotNetCli.RunAsync(
			["msbuild", projectPath, "-getProperty:ProjectAssetsFile"], Path.GetDirectoryName( projectPath )!, cancellationToken );
		var path = result.StandardOutput.Trim( );
		return result.ExitCode == 0 && File.Exists( path ) ? path : null;
	}

	private static AssetsFile Parse( JsonElement root, string projectPath )
	{
		var project = root.GetProperty( "project" );
		var restore = project.GetProperty( "restore" );
		var projectDirectory = Path.GetDirectoryName( projectPath )!;

		var file = new AssetsFile
		{
			ProjectPath = projectPath,
			ProjectName = restore.TryGetProperty( "projectName", out var name ) ? name.GetString( )! : Path.GetFileNameWithoutExtension( projectPath ),
			Version = project.TryGetProperty( "version", out var version ) ? version.GetString( ) : null,
		};

		if ( root.TryGetProperty( "packageFolders", out var packageFolders ) )
		{
			file.PackageFolders.AddRange( packageFolders.EnumerateObject( ).Select( p => p.Name ) );
		}

		var targets = root.GetProperty( "targets" ).EnumerateObject( )
			.Where( t => !t.Name.Contains( '/' ) ) // skip RID-specific targets
			.ToList( );

		var frameworks = project.GetProperty( "frameworks" ).EnumerateObject( ).ToList( );
		for ( var index = 0; index < frameworks.Count; index++ )
		{
			var frameworkProperty = frameworks[index];
			var framework = new AssetsFramework { Alias = frameworkProperty.Name };

			if ( frameworkProperty.Value.TryGetProperty( "dependencies", out var dependencies ) )
			{
				foreach ( var dependency in dependencies.EnumerateObject( ) )
				{
					var target = dependency.Value.TryGetProperty( "target", out var t ) ? t.GetString( ) : "Package";
					if ( string.Equals( target, "Package", StringComparison.OrdinalIgnoreCase ) )
					{
						var range = dependency.Value.TryGetProperty( "version", out var v ) ? v.GetString( ) : null;
						framework.PackageReferences.Add( new AssetsDependency( dependency.Name, range ) );
					}
				}
			}

			if ( restore.TryGetProperty( "frameworks", out var restoreFrameworks )
				&& restoreFrameworks.TryGetProperty( frameworkProperty.Name, out var restoreFramework )
				&& restoreFramework.TryGetProperty( "projectReferences", out var projectReferences ) )
			{
				foreach ( var reference in projectReferences.EnumerateObject( ) )
				{
					var referencePath = reference.Value.TryGetProperty( "projectPath", out var p ) ? p.GetString( )! : reference.Name;
					framework.ProjectReferences.Add( Path.GetFullPath( referencePath, projectDirectory ) );
				}
			}

			// Targets are keyed by the framework alias (assets v3+ uses the short name); fall back to the position.
			var targetEntry = targets.FirstOrDefault( t => string.Equals( t.Name, frameworkProperty.Name, StringComparison.OrdinalIgnoreCase ) );
			if ( targetEntry.Value.ValueKind == JsonValueKind.Undefined && index < targets.Count )
			{
				targetEntry = targets[index];
			}
			if ( targetEntry.Value.ValueKind == JsonValueKind.Object )
			{
				ReadTarget( targetEntry.Value, framework );
			}

			file.Frameworks.Add( framework );
		}

		return file;
	}

	private static void ReadTarget( JsonElement target, AssetsFramework framework )
	{
		foreach ( var entry in target.EnumerateObject( ) )
		{
			if ( !entry.Value.TryGetProperty( "type", out var type ) || type.GetString( ) != "package" )
			{
				continue;
			}
			var separator = entry.Name.LastIndexOf( '/' );
			var id = entry.Name[..separator];
			var version = entry.Name[( separator + 1 )..];

			var dependencies = new List<AssetsDependency>( );
			if ( entry.Value.TryGetProperty( "dependencies", out var deps ) )
			{
				dependencies.AddRange( deps.EnumerateObject( ).Select( d => new AssetsDependency( d.Name, d.Value.GetString( ) ) ) );
			}
			framework.Packages[id] = new AssetsPackage( id, version, dependencies );
		}
	}
}