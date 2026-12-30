using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Tests;

public class CliOptionsTests
{
	[Fact]
	public void Defaults( )
	{
		var options = CliOptions.Parse( [ ] );

		Assert.Null( options.Path );
		Assert.Equal( "table", options.Format );
		Assert.True( options.Restore );
		Assert.True( options.CheckOutdated );
		Assert.True( options.CheckVulnerable );
		Assert.Null( options.FailOn );
	}

	[Fact]
	public void Parses_path_files_and_repeated_excludes( )
	{
		var options = CliOptions.Parse(
			["My.sln", "-f", "JSON", "--svg", "a.svg", "-w", "a.html", "-j", "a.json", "-d", "2", "-e", "Microsoft.*", "--exclude", "System.*", "--no-restore", "--no-outdated"] );

		Assert.Equal( "My.sln", options.Path );
		Assert.Equal( "json", options.Format );
		Assert.Equal( "a.svg", options.SvgFile );
		Assert.Equal( "a.html", options.HtmlFile );
		Assert.Equal( "a.json", options.JsonFile );
		Assert.Equal( 2, options.MaxDepth );
		Assert.Equal( ["Microsoft.*", "System.*"], options.Excludes );
		Assert.False( options.Restore );
		Assert.False( options.CheckOutdated );
	}

	[Fact]
	public void Parses_fail_on( )
	{
		Assert.Equal( PackageStatus.Outdated, CliOptions.Parse( ["--fail-on", "outdated"] ).FailOn );
		Assert.Equal( PackageStatus.Vulnerable, CliOptions.Parse( ["--fail-on", "vulnerable"] ).FailOn );
	}

	[Theory]
	[InlineData( "--unknown" )]
	[InlineData( "--svg" )]
	[InlineData( "--format", "xml" )]
	[InlineData( "--max-depth", "-1" )]
	[InlineData( "--fail-on", "never" )]
	[InlineData( "--fail-on", "vulnerable", "--no-vulnerable" )]
	[InlineData( "a.sln", "b.sln" )]
	public void Rejects_invalid_arguments( params string[ ] args )
	{
		Assert.Throws<ArgumentException>( ( ) => CliOptions.Parse( args ) );
	}
}