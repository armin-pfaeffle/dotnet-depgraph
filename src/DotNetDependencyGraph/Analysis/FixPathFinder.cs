using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Analysis;

/// <summary>
/// Finds out through which direct package references vulnerable packages get into the projects. Works on the packages
/// resolved per project and framework, because the same package can be resolved to different versions elsewhere.
/// </summary>
internal static class FixPathFinder
{
	public static List<FixPath> Find( IEnumerable<(DependencyNode Project, AssetsFramework Framework)> projects, Func<AssetsPackage, DependencyNode?> findNode )
	{
		var result = new Dictionary<(string, string), FixPath>( );
		foreach ( var (project, framework) in projects )
		{
			var direct = framework.PackageReferences.Select( r => r.Id ).ToHashSet( StringComparer.OrdinalIgnoreCase );
			foreach ( var id in direct )
			{
				foreach ( var path in PathsToVulnerable( id, direct, framework, findNode ) )
				{
					var key = (path[0].Id, path[path.Count - 1].Id);
					if ( !result.TryGetValue( key, out var known ) || path.Count < known.Packages.Count )
					{
						var shorter = new FixPath( path );
						shorter.Projects.AddRange( known?.Projects ?? [ ] );
						result[key] = known = shorter;
					}
					if ( !known.Projects.Contains( project ) )
					{
						known.Projects.Add( project );
					}
				}
			}
		}
		return result.Values
			.OrderBy( p => p.Vulnerable.Name, StringComparer.OrdinalIgnoreCase )
			.ThenBy( p => p.Vulnerable.Version, StringComparer.OrdinalIgnoreCase )
			.ThenBy( p => p.Packages.Count )
			.ThenBy( p => p.Reference.Name, StringComparer.OrdinalIgnoreCase )
			.ToList( );
	}

	/// <summary>Shortest paths (breadth-first) from a direct reference to every vulnerable package below it.</summary>
	private static IEnumerable<List<DependencyNode>> PathsToVulnerable(
		string reference, HashSet<string> direct, AssetsFramework framework, Func<AssetsPackage, DependencyNode?> findNode )
	{
		var previous = new Dictionary<string, string?>( StringComparer.OrdinalIgnoreCase ) { [reference] = null };
		var queue = new Queue<string>( [reference] );
		while ( queue.TryDequeue( out var id ) )
		{
			if ( !framework.Packages.TryGetValue( id, out var package ) )
			{
				continue;
			}
			if ( findNode( package ) is { Vulnerabilities.Count: > 0 } )
			{
				var path = new List<DependencyNode>( );
				for ( var step = id; step is not null; step = previous[step] )
				{
					if ( findNode( framework.Packages[step] ) is { } node )
					{
						path.Insert( 0, node );
					}
				}
				yield return path;
			}
			foreach ( var dependency in package.Dependencies )
			{
				// The version of another direct reference is defined by that reference, so updating this one would not help.
				if ( !direct.Contains( dependency.Id ) && previous.TryAdd( dependency.Id, id ) )
				{
					queue.Enqueue( dependency.Id );
				}
			}
		}
	}
}