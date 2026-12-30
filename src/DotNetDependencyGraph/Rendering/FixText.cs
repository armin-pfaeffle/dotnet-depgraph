using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Rendering;

/// <summary>Suggestions how to get rid of a vulnerable package. Whether a newer version is really fixed is not known.</summary>
internal static class FixText
{
	public static string Suggestion( FixPath fix, bool updatesChecked )
	{
		var projects = string.Join( ", ", fix.Projects.Select( p => p.Name ) );
		var reference = fix.Reference;
		var vulnerable = fix.Vulnerable;
		if ( fix.IsDirect )
		{
			return vulnerable.LatestVersion is { } latest ? $"Update {vulnerable.Name} to {latest} in {projects}"
				: updatesChecked ? $"No newer version of {vulnerable.Name} available, used in {projects}"
				: $"Update {vulnerable.Name} in {projects}";
		}
		return (reference.LatestVersion, vulnerable.LatestVersion) switch
		{
			({ } r, { } v ) => $"Update {reference.Name} to {r} in {projects}, or reference {vulnerable.Name} {v} there directly",
			({ } r, null ) => $"Update {reference.Name} to {r} in {projects}",
			(null, { } v ) => $"Reference {vulnerable.Name} {v} directly in {projects} ({reference.Name} has no newer version)",
			_ when updatesChecked => $"No newer version of {reference.Name} or {vulnerable.Name} available, used in {projects}",
			_ => $"Update {reference.Name} in {projects}, or reference a newer {vulnerable.Name} there directly",
		};
	}

	public static string Path( FixPath fix ) => string.Join( " → ", fix.Packages.Select( p => $"{p.Name} {p.Version}" ) );
}