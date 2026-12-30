using DotNetDependencyGraph.Model;

namespace DotNetDependencyGraph.Tests;

public class UpdateLevelTests
{
	[Theory]
	[InlineData( "1.2.3", null, UpdateLevel.None )]
	[InlineData( "1.2.3", "1.2.4", UpdateLevel.Patch )]
	[InlineData( "1.2.3", "1.3.0", UpdateLevel.Minor )]
	[InlineData( "1.2.3", "2.0.0", UpdateLevel.Major )]
	[InlineData( "1.2.3.4", "1.2.3.5", UpdateLevel.Patch )]
	[InlineData( "2.0.0-rc.1", "2.0.0", UpdateLevel.Patch )]
	[InlineData( "9.0.0", "10.0.0-preview.1", UpdateLevel.Major )]
	[InlineData( "1", "1.0.1", UpdateLevel.Patch )]
	public void Depends_on_the_first_part_that_differs( string current, string? latest, UpdateLevel expected )
	{
		Assert.Equal( expected, DependencyNode.GetUpdateLevel( current, latest ) );
	}
}