using DotNetDependencyGraph.Analysis;

namespace DotNetDependencyGraph.Tests;

public sealed class AssetsFileTests : IDisposable
{
	private const string ASSETS = """
		{
		  "version": 3,
		  "targets": {
		    "net8.0": {
		      "A/1.2.0": { "type": "package", "dependencies": { "B": "2.0.0" } },
		      "B/2.1.0": { "type": "package" },
		      "Lib/1.0.0": { "type": "project" }
		    },
		    "net8.0/win-x64": { "RidOnly/1.0.0": { "type": "package" } }
		  },
		  "packageFolders": { "/packages/": {} },
		  "project": {
		    "version": "3.0.0",
		    "restore": {
		      "projectName": "App",
		      "frameworks": { "net8.0": { "projectReferences": { "x": { "projectPath": "../Lib/Lib.csproj" } } } }
		    },
		    "frameworks": { "net8.0": { "dependencies": { "A": { "target": "Package", "version": "[1.0.0, )" } } } }
		  }
		}
		""";

	private readonly TempDirectory _directory = new( );

	public void Dispose( ) => _directory.Dispose( );

	[Fact]
	public async Task Reads_packages_edges_and_project_references( )
	{
		_directory.Write( "App/obj/project.assets.json", ASSETS );
		var project = Path.Combine( _directory.Path, "App", "App.csproj" );

		var assets = await AssetsFile.LoadAsync( project, TestContext.Current.CancellationToken );

		Assert.Equal( "App", assets.ProjectName );
		Assert.Equal( "3.0.0", assets.Version );
		Assert.Equal( ["/packages/"], assets.PackageFolders );

		var framework = Assert.Single( assets.Frameworks );
		Assert.Equal( "net8.0", framework.Alias );
		Assert.Equal( [new AssetsDependency( "A", "[1.0.0, )" )], framework.PackageReferences );
		Assert.Equal( [Path.Combine( _directory.Path, "Lib", "Lib.csproj" )], framework.ProjectReferences );

		// Neither the referenced project nor the RID-specific target counts as a package.
		Assert.Equal( ["A", "B"], framework.Packages.Keys.Order( ) );
		Assert.Equal( "2.1.0", framework.Packages["B"].Version );
		Assert.Equal( [new AssetsDependency( "B", "2.0.0" )], framework.Packages["A"].Dependencies );
	}
}