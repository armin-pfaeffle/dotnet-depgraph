namespace DotNetDependencyGraph.Tests;

/// <summary>Temporary directory that is deleted when the test ends.</summary>
internal sealed class TempDirectory : IDisposable
{
	public string Path { get; } = Directory.CreateTempSubdirectory( "depgraph-tests-" ).FullName;

	public string Write( string relativePath, string content )
	{
		var file = System.IO.Path.GetFullPath( relativePath, Path );
		Directory.CreateDirectory( System.IO.Path.GetDirectoryName( file )! );
		File.WriteAllText( file, content );
		return file;
	}

	public void Dispose( ) => Directory.Delete( Path, true );
}