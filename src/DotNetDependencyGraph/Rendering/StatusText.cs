using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Rendering;

internal static class StatusText
{
	public static string Of( PackageStatus status ) => status switch
	{
		PackageStatus.UpToDate => "up-to-date",
		PackageStatus.Outdated => "outdated",
		PackageStatus.Vulnerable => "vulnerable",
		_ => "unknown",
	};

	public static string Color( PackageStatus status ) => status switch
	{
		PackageStatus.Vulnerable => "#e5534b",
		PackageStatus.Outdated => "#e0a03a",
		PackageStatus.UpToDate => "#57ab5a",
		_ => "#8b8b8b",
	};

	public static string Of( VulnerabilityCheck check ) => check switch
	{
		VulnerabilityCheck.Completed => "completed",
		VulnerabilityCheck.NoData => "no-data",
		_ => "skipped",
	};

	public static string Of( NodeKind kind ) => kind switch
	{
		NodeKind.Solution => "solution",
		NodeKind.Project => "project",
		_ => "package",
	};
}