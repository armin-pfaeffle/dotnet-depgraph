using System.Diagnostics;
using System.Text;

namespace DotNetDependencyGraph.Analysis;

internal sealed record CliResult( int ExitCode, string StandardOutput, string StandardError );

internal static class DotNetCli
{
	public static async Task<CliResult> RunAsync( IEnumerable<string> arguments, string workingDirectory, CancellationToken cancellationToken )
	{
		var startInfo = new ProcessStartInfo( "dotnet" )
		{
			WorkingDirectory = workingDirectory,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8,
		};
		foreach ( var argument in arguments )
		{
			startInfo.ArgumentList.Add( argument );
		}
		// Stable, parseable (English) output independent of the user's locale.
		startInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
		startInfo.Environment["DOTNET_NOLOGO"] = "1";

		using var process = Process.Start( startInfo ) ?? throw new InvalidOperationException( "Could not start 'dotnet'." );
		var stdout = process.StandardOutput.ReadToEndAsync( cancellationToken );
		var stderr = process.StandardError.ReadToEndAsync( cancellationToken );
		await process.WaitForExitAsync( cancellationToken );
		return new CliResult( process.ExitCode, await stdout, await stderr );
	}
}