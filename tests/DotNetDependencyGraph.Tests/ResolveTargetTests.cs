namespace DotNetDependencyGraph.Tests;

public sealed class ResolveTargetTests : IDisposable
{
	private readonly TempDirectory _directory = new( );

	public void Dispose( ) => _directory.Dispose( );

	[Fact]
	public void Prefers_the_solution_over_projects( )
	{
		_directory.Write( "App.csproj", "" );
		var solution = _directory.Write( "App.slnx", "" );

		Assert.Equal( solution, Program.ResolveTarget( _directory.Path ) );
	}

	[Fact]
	public void Falls_back_to_the_only_project( )
	{
		var project = _directory.Write( "App.csproj", "" );

		Assert.Equal( project, Program.ResolveTarget( _directory.Path ) );
	}

	[Fact]
	public void Rejects_ambiguous_directories( )
	{
		_directory.Write( "A.sln", "" );
		_directory.Write( "B.slnx", "" );

		Assert.Throws<ArgumentException>( ( ) => Program.ResolveTarget( _directory.Path ) );
	}

	[Fact]
	public void Rejects_missing_targets( )
	{
		Assert.Throws<FileNotFoundException>( ( ) => Program.ResolveTarget( _directory.Path ) );
		Assert.Throws<FileNotFoundException>( ( ) => Program.ResolveTarget( Path.Combine( _directory.Path, "missing.sln" ) ) );
	}
}