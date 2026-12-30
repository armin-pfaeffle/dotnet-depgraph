using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Tests;

public class ExitCodeTests
{
	[Theory]
	[InlineData( null, PackageStatus.Vulnerable, VulnerabilityCheck.Completed, 0 )]
	[InlineData( PackageStatus.Vulnerable, PackageStatus.Vulnerable, VulnerabilityCheck.Completed, 2 )]
	[InlineData( PackageStatus.Vulnerable, PackageStatus.Outdated, VulnerabilityCheck.Completed, 0 )]
	[InlineData( PackageStatus.Outdated, PackageStatus.Vulnerable, VulnerabilityCheck.Completed, 2 )]
	[InlineData( PackageStatus.Vulnerable, PackageStatus.Unknown, VulnerabilityCheck.NoData, 1 )]
	[InlineData( PackageStatus.Outdated, PackageStatus.Outdated, VulnerabilityCheck.NoData, 2 )]
	[InlineData( PackageStatus.Outdated, PackageStatus.UpToDate, VulnerabilityCheck.Skipped, 0 )]
	public void Reflects_fail_on( PackageStatus? failOn, PackageStatus status, VulnerabilityCheck check, int expected )
	{
		var graph = TestGraph.Create( );
		graph.GetNode( "A" ).Status = status;
		graph.VulnerabilityCheck = check;

		Assert.Equal( expected, Program.GetExitCode( graph, failOn ) );
	}
}