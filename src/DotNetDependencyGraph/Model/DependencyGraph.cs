namespace DotNetDependencyGraph.Model;

public enum NodeKind
{
	Solution,
	Project,
	Package,
}

/// <summary>Ordered by severity, so the "worst" status of a subtree is simply the maximum.</summary>
public enum PackageStatus
{
	Unknown = 0,
	UpToDate = 1,
	Outdated = 2,
	Vulnerable = 3,
}

/// <summary>Part of the version that changes with an update, following semantic versioning.</summary>
public enum UpdateLevel
{
	None,
	Patch,
	Minor,
	Major,
}

public enum VulnerabilityCheck
{
	/// <summary>Not requested.</summary>
	Skipped,

	/// <summary>Requested, but no package source is known to provide vulnerability data.</summary>
	NoData,

	Completed,
}

public sealed record Vulnerability( string Severity, string AdvisoryUrl )
{
	/// <summary>Short advisory id, e.g. "GHSA-5crp-9r3c-p9vr".</summary>
	public string Id => AdvisoryUrl.TrimEnd( '/' ).Split( '/' ).Last( );
}

public sealed class DependencyNode
{
	public required string Id { get; init; }
	public required NodeKind Kind { get; init; }
	public required string Name { get; init; }

	public string? Version { get; set; }
	public string? LatestVersion { get; set; }

	/// <summary>Size of the step from <see cref="Version"/> to <see cref="LatestVersion"/>.</summary>
	public UpdateLevel UpdateLevel => GetUpdateLevel( Version, LatestVersion );

	/// <summary>True for packages that at least one project references itself, false for purely transitive ones.</summary>
	public bool IsDirect { get; set; }

	/// <summary>Source the package was restored from (e.g. https://api.nuget.org/v3/index.json).</summary>
	public string? Feed { get; set; }

	/// <summary>Human-readable feed name (e.g. "nuget.org").</summary>
	public string? FeedName { get; set; }

	/// <summary>Link to the package (version) page on its feed.</summary>
	public string? Link { get; set; }

	/// <summary>
	/// For packages: their own status. For projects and the solution: the worst status
	/// of all packages reachable from them.
	/// </summary>
	public PackageStatus Status { get; set; }

	public List<Vulnerability> Vulnerabilities { get; } = [ ];

	/// <summary>File path for projects and solutions.</summary>
	public string? Path { get; init; }

	/// <summary>Target frameworks of a project.</summary>
	public List<string> Frameworks { get; } = [ ];

	internal static UpdateLevel GetUpdateLevel( string? current, string? latest )
	{
		if ( current is null || latest is null )
		{
			return UpdateLevel.None;
		}
		var from = Numbers( current );
		var to = Numbers( latest );
		return from.Major != to.Major ? UpdateLevel.Major
			: from.Minor != to.Minor ? UpdateLevel.Minor
			: UpdateLevel.Patch;
	}

	private static (string Major, string Minor) Numbers( string version )
	{
		var parts = version.Split( '-', '+' )[0].Split( '.' );
		return (parts[0], parts.Length > 1 ? parts[1] : "0");
	}
}

/// <summary>Shortest way from a direct package reference to a vulnerable package (both included).</summary>
public sealed class FixPath( IReadOnlyList<DependencyNode> packages )
{
	public IReadOnlyList<DependencyNode> Packages { get; } = packages;

	/// <summary>Projects containing the direct reference.</summary>
	public List<DependencyNode> Projects { get; } = [ ];

	public DependencyNode Reference => Packages[0];
	public DependencyNode Vulnerable => Packages[Packages.Count - 1];
	public bool IsDirect => Packages.Count == 1;
}

/// <param name="Framework">Target framework this edge applies to.</param>
/// <param name="VersionRange">Requested version (range) of the dependency.</param>
public sealed record DependencyEdge( string From, string To, string Framework, string? VersionRange );

public sealed class DependencyGraph
{
	private readonly Dictionary<string, DependencyNode> _nodes = new( StringComparer.OrdinalIgnoreCase );
	private readonly List<DependencyEdge> _edges = [ ];
	private readonly HashSet<(string, string, string)> _edgeKeys = [ ];

	public DependencyGraph( DependencyNode root )
	{
		Root = root;
		_nodes[root.Id] = root;
	}

	public DependencyNode Root { get; }

	/// <summary>Tells whether the absence of vulnerabilities is meaningful.</summary>
	public VulnerabilityCheck VulnerabilityCheck { get; set; }

	/// <summary>False if packages were not checked for newer versions.</summary>
	public bool UpdatesChecked { get; set; }

	/// <summary>How vulnerable packages get into the projects.</summary>
	public List<FixPath> FixPaths { get; } = [ ];

	public IReadOnlyCollection<DependencyNode> Nodes => _nodes.Values;
	public IReadOnlyList<DependencyEdge> Edges => _edges;

	public bool TryGetNode( string id, out DependencyNode node ) => _nodes.TryGetValue( id, out node! );

	public DependencyNode GetNode( string id ) => _nodes[id];

	public DependencyNode GetOrAdd( string id, Func<DependencyNode> factory )
	{
		if ( !_nodes.TryGetValue( id, out var node ) )
		{
			node = factory( );
			_nodes[id] = node;
		}
		return node;
	}

	public void AddEdge( DependencyEdge edge )
	{
		if ( _edgeKeys.Add( (edge.From.ToLowerInvariant( ), edge.To.ToLowerInvariant( ), edge.Framework) ) )
		{
			_edges.Add( edge );
		}
	}

	public IEnumerable<DependencyEdge> OutgoingEdges( string id ) =>
		_edges.Where( e => string.Equals( e.From, id, StringComparison.OrdinalIgnoreCase ) );

	/// <summary>Removes all nodes (except the root) matching <paramref name="remove"/>, including their edges.</summary>
	public void RemoveNodes( Func<DependencyNode, bool> remove )
	{
		var removed = _nodes.Values.Where( n => n != Root && remove( n ) ).Select( n => n.Id ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		if ( removed.Count == 0 )
		{
			return;
		}
		foreach ( var id in removed )
		{
			_nodes.Remove( id );
		}
		_edges.RemoveAll( e => removed.Contains( e.From ) || removed.Contains( e.To ) );
		_edgeKeys.RemoveWhere( k => removed.Contains( k.Item1 ) || removed.Contains( k.Item2 ) );
	}

	/// <summary>Removes nodes that can no longer be reached from the root.</summary>
	public void RemoveUnreachable( )
	{
		var reachable = new HashSet<string>( StringComparer.OrdinalIgnoreCase ) { Root.Id };
		var stack = new Stack<string>( [Root.Id] );
		var outgoing = _edges.ToLookup( e => e.From, StringComparer.OrdinalIgnoreCase );
		while ( stack.Count > 0 )
		{
			foreach ( var edge in outgoing[stack.Pop( )] )
			{
				if ( reachable.Add( edge.To ) )
				{
					stack.Push( edge.To );
				}
			}
		}
		RemoveNodes( n => !reachable.Contains( n.Id ) );
	}
}