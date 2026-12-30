using DotNetDependencyGraph.Model;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetDependencyGraph.Rendering;

/// <summary>Renders the graph as JSON: a flat list of nodes plus the edges between them.</summary>
internal static class JsonRenderer
{
	private static readonly JsonSerializerOptions SERIALIZER_OPTIONS = new( )
	{
		WriteIndented = true,
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
		Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
	};

	public static string Render( DependencyGraph graph )
	{
		var packages = graph.Nodes.Where( n => n.Kind == NodeKind.Package ).ToList( );
		var document = new
		{
			root = graph.Root.Id,
			generatedAt = DateTimeOffset.Now,
			summary = new
			{
				vulnerabilityCheck = StatusText.Of( graph.VulnerabilityCheck ),
				projects = graph.Nodes.Count( n => n.Kind == NodeKind.Project ),
				packages = packages.Count,
				vulnerable = packages.Count( p => p.Status == PackageStatus.Vulnerable ),
				outdated = packages.Count( p => p.Status == PackageStatus.Outdated ),
				upToDate = packages.Count( p => p.Status == PackageStatus.UpToDate ),
				updates = new
				{
					major = packages.Count( p => p.IsDirect && p.UpdateLevel == UpdateLevel.Major ),
					minor = packages.Count( p => p.IsDirect && p.UpdateLevel == UpdateLevel.Minor ),
					patch = packages.Count( p => p.IsDirect && p.UpdateLevel == UpdateLevel.Patch ),
					transitive = packages.Count( p => !p.IsDirect && p.UpdateLevel != UpdateLevel.None ),
				},
			},
			nodes = graph.Nodes.Select( n => new
			{
				id = n.Id,
				kind = StatusText.Of( n.Kind ),
				name = n.Name,
				version = n.Version,
				latestVersion = n.LatestVersion,
				updateLevel = n.UpdateLevel == UpdateLevel.None ? null : StatusText.Of( n.UpdateLevel ),
				direct = n.Kind == NodeKind.Package ? n.IsDirect : ( bool? ) null,
				status = StatusText.Of( n.Status ),
				feed = n.Feed,
				feedName = n.FeedName,
				link = n.Link,
				path = n.Path,
				frameworks = n.Frameworks.Count > 0 ? n.Frameworks : null,
				vulnerabilities = n.Vulnerabilities.Count > 0
					? n.Vulnerabilities.Select( v => new { id = v.Id, severity = v.Severity, advisoryUrl = v.AdvisoryUrl } )
					: null,
			} ),
			edges = graph.Edges.Select( e => new
			{
				from = e.From,
				to = e.To,
				framework = e.Framework.Length > 0 ? e.Framework : null,
				versionRange = e.VersionRange,
			} ),
			fixes = graph.FixPaths.Select( f => new
			{
				vulnerable = f.Vulnerable.Id,
				reference = f.Reference.Id,
				projects = f.Projects.Select( p => p.Id ),
				path = f.Packages.Select( p => p.Id ),
				suggestion = FixText.Suggestion( f, graph.UpdatesChecked ),
			} ),
		};
		return JsonSerializer.Serialize( document, SERIALIZER_OPTIONS );
	}
}