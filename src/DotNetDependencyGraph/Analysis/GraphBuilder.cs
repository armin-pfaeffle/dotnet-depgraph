using DotNetDependencyGraph.Model;
using System.Text.RegularExpressions;

namespace DotNetDependencyGraph.Analysis;

internal sealed class GraphOptions
{
	public required string TargetPath { get; init; }
	public bool Restore { get; init; } = true;
	public bool CheckOutdated { get; init; } = true;
	public bool CheckVulnerable { get; init; } = true;

	/// <summary>Source to take vulnerability data from instead of the configured ones.</summary>
	public string? VulnerabilitySource { get; init; }

	public bool IncludePrerelease { get; init; }
	public int? MaxDepth { get; init; }
	public IReadOnlyList<string> Excludes { get; init; } = [ ];
}

internal sealed class GraphBuilder( Action<string> log )
{
	private static readonly HttpClient HTTP_CLIENT = new( ) { Timeout = TimeSpan.FromSeconds( 10 ) };

	private readonly FeedResolver _feeds = new( );
	private readonly VulnerabilityDataProbe _probe = new( HTTP_CLIENT );

	public async Task<DependencyGraph> BuildAsync( GraphOptions options, CancellationToken cancellationToken )
	{
		var targetPath = Path.GetFullPath( options.TargetPath );
		var isSolution = IsSolution( targetPath );
		var workingDirectory = Path.GetDirectoryName( targetPath )!;

		if ( options.Restore )
		{
			log( $"Restoring {Path.GetFileName( targetPath )} ..." );
			var restore = await DotNetCli.RunAsync( ["restore", targetPath], workingDirectory, cancellationToken );
			if ( restore.ExitCode != 0 )
			{
				throw new InvalidOperationException( $"'dotnet restore' failed:{Environment.NewLine}{restore.StandardOutput}{restore.StandardError}".TrimEnd( ) );
			}
		}

		log( "Listing packages" + ( options.CheckOutdated ? ", checking for updates" : "" ) + ( options.CheckVulnerable ? ", checking for vulnerabilities" : "" ) + " ..." );
		var plainTask = PackageListReader.RunAsync( targetPath, PackageListMode.Plain, false, cancellationToken );
		var statusTask = ListStatusAsync( targetPath, options, cancellationToken );
		var plain = await plainTask;
		var (outdated, vulnerable) = await statusTask;
		var covered = new HashSet<string>( plain.ProjectPaths, StringComparer.OrdinalIgnoreCase ) { targetPath };
		LogProblems( plain, outdated, vulnerable );

		var projectPaths = isSolution ? plain.ProjectPaths : [targetPath];
		if ( projectPaths.Count == 0 )
		{
			throw new InvalidOperationException( $"No projects found in '{targetPath}'." );
		}

		DependencyGraph graph;
		if ( isSolution )
		{
			graph = new DependencyGraph( new DependencyNode
			{
				Id = $"solution:{targetPath}",
				Kind = NodeKind.Solution,
				Name = Path.GetFileName( targetPath ),
				Path = targetPath,
			} );
		}
		else
		{
			graph = new DependencyGraph( CreateProjectNode( targetPath ) );
		}

		log( "Reading dependency graph ..." );
		var queue = new Queue<string>( projectPaths );
		var resolved = new List<(DependencyNode Project, AssetsFramework Framework)>( );
		var visited = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		while ( queue.TryDequeue( out var projectPath ) )
		{
			if ( !visited.Add( projectPath ) )
			{
				continue;
			}
			var assets = await AssetsFile.LoadAsync( projectPath, cancellationToken );
			var projectNode = graph.GetOrAdd( projectPath, ( ) => CreateProjectNode( projectPath ) );
			projectNode.Version = assets.Version;
			projectNode.Frameworks.AddRange( assets.Frameworks.Select( f => f.Alias ) );

			foreach ( var framework in assets.Frameworks )
			{
				resolved.Add( (projectNode, framework) );
				foreach ( var reference in framework.ProjectReferences )
				{
					graph.GetOrAdd( reference, ( ) => CreateProjectNode( reference ) );
					graph.AddEdge( new DependencyEdge( projectNode.Id, reference, framework.Alias, null ) );
					queue.Enqueue( reference );
				}

				foreach ( var reference in framework.PackageReferences )
				{
					if ( framework.Packages.TryGetValue( reference.Id, out var package ) )
					{
						var packageNode = GetOrAddPackage( graph, package, assets );
						packageNode.IsDirect = true;
						graph.AddEdge( new DependencyEdge( projectNode.Id, packageNode.Id, framework.Alias, reference.VersionRange ) );
					}
				}

				foreach ( var package in framework.Packages.Values )
				{
					var packageNode = GetOrAddPackage( graph, package, assets );
					foreach ( var dependency in package.Dependencies )
					{
						if ( framework.Packages.TryGetValue( dependency.Id, out var target ) )
						{
							var dependencyNode = GetOrAddPackage( graph, target, assets );
							graph.AddEdge( new DependencyEdge( packageNode.Id, dependencyNode.Id, framework.Alias, dependency.VersionRange ) );
						}
					}
				}
			}
		}

		if ( isSolution )
		{
			// The solution points to its entry projects only; referenced projects hang below their consumers.
			var referenced = graph.Edges.Select( e => e.To ).ToHashSet( StringComparer.OrdinalIgnoreCase );
			foreach ( var projectPath in projectPaths.Where( p => !referenced.Contains( p ) ) )
			{
				graph.AddEdge( new DependencyEdge( graph.Root.Id, projectPath, "", null ) );
			}
		}

		// Packages of referenced projects show up in the referencing project's assets file, too.
		// They are only connected through the project reference, so drop the dangling copies.
		graph.RemoveUnreachable( );

		// Referenced projects outside the solution (or below a single project) were not part of the
		// package listing above; check their packages, too, so their status is not missing.
		var uncovered = visited.Where( p => !covered.Contains( p ) ).ToList( );
		var vulnerableReports = new List<PackageListReport?> { vulnerable };
		if ( uncovered.Count > 0 && ( options.CheckOutdated || options.CheckVulnerable ) )
		{
			log( $"Checking {uncovered.Count} referenced project(s) ..." );
			var results = await Task.WhenAll( uncovered.Select( p => ListStatusAsync( p, options, cancellationToken ) ) );
			vulnerableReports.AddRange( results.Select( r => r.Vulnerable ) );
			foreach ( var (o, v) in results )
			{
				outdated?.MergeFrom( o! );
				vulnerable?.MergeFrom( v! );
				LogProblems( o, v );
			}
		}

		graph.VulnerabilityCheck = await CheckVulnerabilityDataAsync( vulnerableReports.OfType<PackageListReport>( ).ToList( ), cancellationToken );
		graph.UpdatesChecked = outdated is not null;
		ApplyStatus( graph, outdated, vulnerable );
		AggregateStatus( graph );
		graph.FixPaths.AddRange( FixPathFinder.Find( resolved, p => graph.TryGetNode( PackageNodeId( p ), out var node ) ? node : null ) );
		ApplyFilters( graph, options );
		graph.FixPaths.RemoveAll( p => !graph.TryGetNode( p.Vulnerable.Id, out _ ) );
		return graph;
	}

	private static async Task<(PackageListReport? Outdated, PackageListReport? Vulnerable)> ListStatusAsync(
		string path, GraphOptions options, CancellationToken cancellationToken )
	{
		var outdated = RunIf( options.CheckOutdated, ( ) => PackageListReader.RunAsync( path, PackageListMode.Outdated, options.IncludePrerelease, cancellationToken ) );
		var vulnerable = RunIf( options.CheckVulnerable, ( ) => PackageListReader.RunAsync( path, PackageListMode.Vulnerable, false, cancellationToken, options.VulnerabilitySource ) );
		return (await outdated, await vulnerable);
	}

	private static async Task<PackageListReport?> RunIf( bool condition, Func<Task<PackageListReport>> run ) =>
		condition ? await run( ) : null;

	/// <summary>Every report needs a source with vulnerability data, because projects can use different NuGet configurations.</summary>
	private async Task<VulnerabilityCheck> CheckVulnerabilityDataAsync( List<PackageListReport> reports, CancellationToken cancellationToken )
	{
		if ( reports.Count == 0 )
		{
			return VulnerabilityCheck.Skipped;
		}
		foreach ( var report in reports )
		{
			if ( !await _probe.AnyProvidesDataAsync( report.Sources, cancellationToken ) )
			{
				var sources = report.Sources.Count > 0 ? string.Join( ", ", report.Sources ) : "none";
				log( $"warning: Vulnerabilities could not be checked, because no package source is known to provide vulnerability data (sources: {sources}). "
					+ "Use --vulnerability-source https://api.nuget.org/v3/index.json or configure <auditSources> in nuget.config." );
				return VulnerabilityCheck.NoData;
			}
		}
		return VulnerabilityCheck.Completed;
	}

	private void LogProblems( params PackageListReport?[ ] reports )
	{
		foreach ( var problem in reports.Where( r => r is not null ).SelectMany( r => r!.Problems ).Distinct( ) )
		{
			log( $"warning: {problem}" );
		}
	}

	public static bool IsSolution( string path ) =>
		path.EndsWith( ".sln", StringComparison.OrdinalIgnoreCase ) || path.EndsWith( ".slnx", StringComparison.OrdinalIgnoreCase )
		|| path.EndsWith( ".slnf", StringComparison.OrdinalIgnoreCase );

	private static DependencyNode CreateProjectNode( string projectPath ) => new( )
	{
		Id = projectPath,
		Kind = NodeKind.Project,
		Name = Path.GetFileNameWithoutExtension( projectPath ),
		Path = projectPath,
	};

	private static string PackageNodeId( AssetsPackage package ) => $"package:{package.Id}/{package.Version}";

	private DependencyNode GetOrAddPackage( DependencyGraph graph, AssetsPackage package, AssetsFile assets ) =>
		graph.GetOrAdd( PackageNodeId( package ), ( ) =>
		{
			var feed = _feeds.Resolve( package.Id, package.Version, assets.PackageFolders );
			return new DependencyNode
			{
				Id = PackageNodeId( package ),
				Kind = NodeKind.Package,
				Name = package.Id,
				Version = package.Version,
				Feed = feed.Source,
				FeedName = feed.Name,
				Link = feed.Link,
			};
		} );

	internal static void ApplyStatus( DependencyGraph graph, PackageListReport? outdated, PackageListReport? vulnerable )
	{
		foreach ( var node in graph.Nodes.Where( n => n.Kind == NodeKind.Package ) )
		{
			var key = PackageListReport.Key( node.Name, node.Version! );
			if ( outdated?.LatestVersions.TryGetValue( key, out var latest ) == true )
			{
				node.LatestVersion = latest;
			}
			if ( vulnerable?.Vulnerabilities.TryGetValue( key, out var vulnerabilities ) == true )
			{
				node.Vulnerabilities.AddRange( vulnerabilities );
			}

			node.Status = node.Vulnerabilities.Count > 0 ? PackageStatus.Vulnerable
				: node.LatestVersion is not null ? PackageStatus.Outdated
				: outdated is not null && graph.VulnerabilityCheck != VulnerabilityCheck.NoData ? PackageStatus.UpToDate
				: PackageStatus.Unknown;
		}
	}

	/// <summary>Projects and the solution get the worst status of everything they (transitively) depend on.</summary>
	internal static void AggregateStatus( DependencyGraph graph )
	{
		var outgoing = graph.Edges.ToLookup( e => e.From, StringComparer.OrdinalIgnoreCase );
		var memo = new Dictionary<string, PackageStatus>( StringComparer.OrdinalIgnoreCase );

		PackageStatus Visit( DependencyNode node )
		{
			if ( memo.TryGetValue( node.Id, out var known ) )
			{
				return known;
			}
			memo[node.Id] = node.Status; // cycle guard
			var status = node.Status;
			foreach ( var edge in outgoing[node.Id] )
			{
				var child = Visit( graph.GetNode( edge.To ) );
				if ( child > status )
				{
					status = child;
				}
			}
			memo[node.Id] = status;
			if ( node.Kind != NodeKind.Package )
			{
				node.Status = status;
			}
			return status;
		}

		foreach ( var node in graph.Nodes.ToList( ) )
		{
			Visit( node );
		}
	}

	internal static void ApplyFilters( DependencyGraph graph, GraphOptions options )
	{
		if ( options.Excludes.Count > 0 )
		{
			var patterns = options.Excludes
				.Select( p => new Regex( "^" + Regex.Escape( p ).Replace( @"\*", ".*" ).Replace( @"\?", "." ) + "$", RegexOptions.IgnoreCase ) )
				.ToList( );
			graph.RemoveNodes( n => n.Kind == NodeKind.Package && patterns.Any( p => p.IsMatch( n.Name ) ) );
			graph.RemoveUnreachable( );
		}

		if ( options.MaxDepth is { } maxDepth )
		{
			// Depth of a package = shortest distance from any project (direct references have depth 1).
			var depth = new Dictionary<string, int>( StringComparer.OrdinalIgnoreCase );
			var queue = new Queue<string>( );
			foreach ( var node in graph.Nodes.Where( n => n.Kind != NodeKind.Package ) )
			{
				depth[node.Id] = 0;
				queue.Enqueue( node.Id );
			}
			var outgoing = graph.Edges.ToLookup( e => e.From, StringComparer.OrdinalIgnoreCase );
			while ( queue.TryDequeue( out var id ) )
			{
				foreach ( var edge in outgoing[id] )
				{
					if ( !depth.ContainsKey( edge.To ) )
					{
						depth[edge.To] = depth[id] + 1;
						queue.Enqueue( edge.To );
					}
				}
			}
			graph.RemoveNodes( n => n.Kind == NodeKind.Package && depth.GetValueOrDefault( n.Id, int.MaxValue ) > maxDepth );
		}
	}
}