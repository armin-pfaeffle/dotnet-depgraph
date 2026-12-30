using DotNetDependencyGraph.Analysis;
using DotNetDependencyGraph.Model;
using DotNetDependencyGraph.Rendering;
using System.Text;

namespace DotNetDependencyGraph;

internal static class Program
{
	private const string USAGE = """
		dotnet-depgraph – dependency graph for .NET solutions and projects

		Usage:
		  dotnet-depgraph [<solution|project|directory>] [options]

		Options:
		  -f, --format <table|json|none>  Console output format (default: table)
		  -s, --svg <file>                Write the graph as SVG
		  -w, --html <file>               Write an interactive HTML page (filter, selectable tags, pan & zoom)
		  -j, --json <file>               Write the graph as JSON
		  -d, --max-depth <n>             Only show packages up to depth n (1 = direct references)
		  -e, --exclude <pattern>         Exclude packages by wildcard pattern, e.g. "Microsoft.*" (repeatable)
		      --prerelease                Consider prerelease versions when checking for updates
		      --no-outdated               Skip the check for newer versions (no feed access needed)
		      --no-vulnerable             Skip the check for known vulnerabilities
		      --vulnerability-source <url>
		                                  Take vulnerability data from this source, e.g. https://api.nuget.org/v3/index.json
		      --no-restore                Do not run 'dotnet restore' first
		      --urls                      Show the full package link column in the table
		      --no-color                  Disable colored console output
		      --fail-on <vulnerable|outdated>
		                                  Exit with code 2 if any package has (at least) this status
		  -h, --help                      Show this help

		Status per package: up-to-date, outdated (newer version available), vulnerable (known advisory).
		Projects and the solution show the worst status of their dependencies.
		""";

	public static async Task<int> Main( string[ ] args )
	{
		Console.OutputEncoding = Encoding.UTF8;

		CliOptions options;
		try
		{
			options = CliOptions.Parse( args );
		}
		catch ( ArgumentException ex )
		{
			Console.Error.WriteLine( $"error: {ex.Message}" );
			Console.Error.WriteLine( "Run 'dotnet-depgraph --help' for usage." );
			return 1;
		}
		if ( options.ShowHelp )
		{
			Console.WriteLine( USAGE );
			return 0;
		}

		using var cancellation = new CancellationTokenSource( );
		Console.CancelKeyPress += ( _, e ) =>
		{
			e.Cancel = true;
			cancellation.Cancel( );
		};

		try
		{
			var target = ResolveTarget( options.Path );
			var builder = new GraphBuilder( message => Console.Error.WriteLine( Dim( message, options ) ) );
			var graph = await builder.BuildAsync( new GraphOptions
			{
				TargetPath = target,
				Restore = options.Restore,
				CheckOutdated = options.CheckOutdated,
				CheckVulnerable = options.CheckVulnerable,
				VulnerabilitySource = options.VulnerabilitySource,
				IncludePrerelease = options.IncludePrerelease,
				MaxDepth = options.MaxDepth,
				Excludes = options.Excludes,
			}, cancellation.Token );

			if ( options.SvgFile is { } svgFile )
			{
				await File.WriteAllTextAsync( svgFile, SvgRenderer.Render( graph ), cancellation.Token );
				Console.Error.WriteLine( Dim( $"SVG written to {Path.GetFullPath( svgFile )}", options ) );
			}
			if ( options.HtmlFile is { } htmlFile )
			{
				await File.WriteAllTextAsync( htmlFile, HtmlRenderer.Render( graph ), cancellation.Token );
				Console.Error.WriteLine( Dim( $"HTML written to {Path.GetFullPath( htmlFile )}", options ) );
			}
			if ( options.JsonFile is { } jsonFile )
			{
				await File.WriteAllTextAsync( jsonFile, JsonRenderer.Render( graph ), cancellation.Token );
				Console.Error.WriteLine( Dim( $"JSON written to {Path.GetFullPath( jsonFile )}", options ) );
			}

			switch ( options.Format )
			{
				case "json":
					Console.WriteLine( JsonRenderer.Render( graph ) );
					break;
				case "table":
					Console.Error.WriteLine( );
					Console.Write( new TreeTableRenderer( new TreeTableOptions
					{
						UseColor = options.UseColor,
						UseHyperlinks = options.UseColor && SupportsHyperlinks( ),
						ShowUrls = options.ShowUrls,
					} ).Render( graph ) );
					break;
			}

			return GetExitCode( graph, options.FailOn );
		}
		catch ( OperationCanceledException )
		{
			return 130;
		}
		catch ( Exception ex ) when ( ex is InvalidOperationException or FileNotFoundException or ArgumentException )
		{
			Console.Error.WriteLine( $"error: {ex.Message}" );
			return 1;
		}
	}

	/// <summary>2 if a package has (at least) the given status, 1 if that cannot be ruled out.</summary>
	internal static int GetExitCode( DependencyGraph graph, PackageStatus? failOn )
	{
		if ( failOn is not { } status )
		{
			return 0;
		}
		if ( graph.Nodes.Any( n => n.Kind == NodeKind.Package && n.Status >= status ) )
		{
			return 2;
		}
		if ( graph.VulnerabilityCheck == VulnerabilityCheck.NoData )
		{
			Console.Error.WriteLine( "error: --fail-on cannot be evaluated without vulnerability data." );
			return 1;
		}
		return 0;
	}

	/// <summary>Accepts a solution/project file or a directory containing exactly one solution (preferred) or project.</summary>
	internal static string ResolveTarget( string? path )
	{
		path = Path.GetFullPath( path ?? Directory.GetCurrentDirectory( ) );
		if ( File.Exists( path ) )
		{
			return path;
		}
		if ( !Directory.Exists( path ) )
		{
			throw new FileNotFoundException( $"'{path}' does not exist." );
		}

		var solutions = Directory.EnumerateFiles( path )
			.Where( f => f.EndsWith( ".sln", StringComparison.OrdinalIgnoreCase ) || f.EndsWith( ".slnx", StringComparison.OrdinalIgnoreCase ) )
			.ToList( );
		if ( solutions.Count == 1 )
		{
			return solutions[0];
		}
		if ( solutions.Count > 1 )
		{
			throw new ArgumentException( $"Multiple solution files found in '{path}', please specify one: {string.Join( ", ", solutions.Select( Path.GetFileName ) )}" );
		}

		var projects = Directory.EnumerateFiles( path, "*.*proj" ).ToList( );
		return projects.Count switch
		{
			1 => projects[0],
			0 => throw new FileNotFoundException( $"No solution or project file found in '{path}'." ),
			_ => throw new ArgumentException( $"Multiple project files found in '{path}', please specify one: {string.Join( ", ", projects.Select( Path.GetFileName ) )}" ),
		};
	}

	private static bool SupportsHyperlinks( ) =>
		Environment.GetEnvironmentVariable( "WT_SESSION" ) is not null
		|| Environment.GetEnvironmentVariable( "TERM_PROGRAM" ) is "vscode" or "iTerm.app" or "WezTerm"
		|| Environment.GetEnvironmentVariable( "VTE_VERSION" ) is not null;

	private static string Dim( string text, CliOptions options ) => options.UseColorStdErr ? $"\u001b[2m{text}\u001b[0m" : text;
}

internal sealed class CliOptions
{
	public string? Path { get; private set; }
	public string Format { get; private set; } = "table";
	public string? SvgFile { get; private set; }
	public string? HtmlFile { get; private set; }
	public string? JsonFile { get; private set; }
	public int? MaxDepth { get; private set; }
	public List<string> Excludes { get; } = [ ];
	public bool IncludePrerelease { get; private set; }
	public bool CheckOutdated { get; private set; } = true;
	public bool CheckVulnerable { get; private set; } = true;
	public string? VulnerabilitySource { get; private set; }
	public bool Restore { get; private set; } = true;
	public bool ShowUrls { get; private set; }
	public bool UseColor { get; private set; }
	public bool UseColorStdErr { get; private set; }
	public PackageStatus? FailOn { get; private set; }
	public bool ShowHelp { get; private set; }

	public static CliOptions Parse( string[ ] args )
	{
		var options = new CliOptions( );
		var noColor = Environment.GetEnvironmentVariable( "NO_COLOR" ) is { Length: > 0 };

		for ( var i = 0; i < args.Length; i++ )
		{
			var arg = args[i];
			string Value( ) => i + 1 < args.Length ? args[++i] : throw new ArgumentException( $"Missing value for '{arg}'." );

			switch ( arg )
			{
				case "-h" or "--help" or "-?":
					options.ShowHelp = true;
					break;
				case "-f" or "--format":
					options.Format = Value( ).ToLowerInvariant( );
					if ( options.Format is not ( "table" or "json" or "none" ) )
					{
						throw new ArgumentException( $"Unknown format '{options.Format}'. Use table, json or none." );
					}
					break;
				case "-s" or "--svg":
					options.SvgFile = Value( );
					break;
				case "-w" or "--html":
					options.HtmlFile = Value( );
					break;
				case "-j" or "--json":
					options.JsonFile = Value( );
					break;
				case "-d" or "--max-depth":
					options.MaxDepth = int.TryParse( Value( ), out var depth ) && depth >= 0
						? depth
						: throw new ArgumentException( "--max-depth expects a non-negative number." );
					break;
				case "-e" or "--exclude":
					options.Excludes.Add( Value( ) );
					break;
				case "--prerelease":
					options.IncludePrerelease = true;
					break;
				case "--no-outdated":
					options.CheckOutdated = false;
					break;
				case "--no-vulnerable":
					options.CheckVulnerable = false;
					break;
				case "--vulnerability-source":
					options.VulnerabilitySource = Value( );
					break;
				case "--no-restore":
					options.Restore = false;
					break;
				case "--urls":
					options.ShowUrls = true;
					break;
				case "--no-color":
					noColor = true;
					break;
				case "--fail-on":
					options.FailOn = Value( ).ToLowerInvariant( ) switch
					{
						"vulnerable" => PackageStatus.Vulnerable,
						"outdated" => PackageStatus.Outdated,
						var other => throw new ArgumentException( $"Unknown --fail-on value '{other}'. Use vulnerable or outdated." ),
					};
					break;
				default:
					if ( arg.StartsWith( '-' ) )
					{
						throw new ArgumentException( $"Unknown option '{arg}'." );
					}
					if ( options.Path is not null )
					{
						throw new ArgumentException( $"Unexpected argument '{arg}'." );
					}
					options.Path = arg;
					break;
			}
		}

		if ( options.FailOn == PackageStatus.Vulnerable && !options.CheckVulnerable )
		{
			throw new ArgumentException( "--fail-on vulnerable cannot be combined with --no-vulnerable." );
		}

		options.UseColor = !noColor && !Console.IsOutputRedirected;
		options.UseColorStdErr = !noColor && !Console.IsErrorRedirected;
		return options;
	}
}