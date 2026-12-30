# dotnet-depgraph

[![CI](https://github.com/armin-pfaeffle/dotnet-depgraph/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/armin-pfaeffle/dotnet-depgraph/actions/workflows/ci.yml)

Shows the dependency graph of a .NET solution or project, including transitive NuGet packages, and tells you which
packages are vulnerable or outdated. Output as a tree table in the console, JSON, SVG or an interactive HTML page.

![Interactive HTML page](https://raw.githubusercontent.com/armin-pfaeffle/dotnet-depgraph/main/docs/screenshot.png)

## Installation

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download) or newer. The analyzed projects can target older
frameworks.

Until the package is available on nuget.org, build and install it from source:

```bash
dotnet pack src/DotNetDependencyGraph -o nupkg
dotnet tool install -g DotNetDependencyGraph --add-source ./nupkg
```

## Quick start

```bash
# Tree table in the console (solution or project in the current directory)
dotnet-depgraph

# Interactive HTML page
dotnet-depgraph MySolution.sln --html graph.html

# Fail a CI build if a vulnerable package is referenced
dotnet-depgraph MySolution.sln --fail-on vulnerable
```

## Status

| Status       | Meaning                                                  |
|--------------|----------------------------------------------------------|
| `vulnerable` | a known security advisory exists for the resolved version |
| `outdated`   | a newer version is available on the feed                 |
| `up-to-date` | the resolved version is the latest one                   |
| `unknown`    | not checked, or no vulnerability data available          |

Projects and the solution show the *worst* status of everything they depend on.

Each node contains name, version, latest version, feed and a link to the package page on that feed
(nuget.org, Azure DevOps Artifacts and GitHub Packages are recognized; other feeds link to the feed URL).

### Fixing vulnerable packages

A vulnerable package is often not referenced by your project, but by one of its packages. For each one the tool shows
the way it gets in and what to update:

```
  ● Microsoft.Extensions.Caching.Memory 8.0.0  High      https://github.com/advisories/GHSA-qj66-m88j-hmgj
      via Microsoft.EntityFrameworkCore 8.0.0 → Microsoft.Extensions.Caching.Memory 8.0.0
      → Update Microsoft.EntityFrameworkCore to 11.0.1 in Lib, or reference Microsoft.Extensions.Caching.Memory 11.0.1 there directly
```

The suggestions name the latest version. The tool does not check whether it fixes the vulnerability, or whether an
older version would be enough. Run it again after the update.

### Major, minor and patch updates

`outdated` is followed by the size of the step to the latest version, based on semantic versioning. Updates of direct
references are listed separately, because transitive packages usually follow them.

### Private feeds without vulnerability data

Vulnerabilities can only be found if a package source publishes vulnerability data. nuget.org does, many private feeds
and all local folders do not. If no configured source is known to provide it, the tool prints a warning, shows packages
as `unknown` instead of `up-to-date`, and `--fail-on` fails with exit code 1. To fix that, pass
`--vulnerability-source https://api.nuget.org/v3/index.json`, or configure it permanently in `nuget.config`:

```xml
<auditSources>
  <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
</auditSources>
```

This source is only used for vulnerability data, not to restore packages.

## Output

* **Console tree table** (default) – a tree list with version, latest version, status and feed columns
* **JSON** – `nodes` + `edges` (`-f json` on stdout or `--json <file>`)
* **SVG** – static node-editor style graph, root on the left (`--svg <file>`). Each card lists label/value rows;
  feed and advisory entries are links.
* **Interactive HTML** – the same graph in a single self-contained file (`--html <file>`), drawn on a canvas so
  large solutions stay fluid.

Examples: [docs/example.svg](docs/example.svg) and [docs/example.html](docs/example.html) (download it and open it in a
browser).

### Using the HTML page

* Click a card or a tag (project, package or status) to select it. Ctrl/Cmd+click adds to the selection.
* **Fix vulnerabilities** lists the suggestions; click one to see only its way through the graph.
* **Available updates** selects direct references by major, minor or patch update, or all outdated transitive packages.
* **References** shows what the selection depends on, **Referenced by** what depends on it, each **direct only** or
  **including transitive**. The result is highlighted in the graph and listed in the sidebar.
* Type in the filter to find packages; "Select matches" selects all of them.
* Drag to pan, use the mouse wheel to zoom. `/` focuses the filter, `Esc` clears the selection.

## Options

```
dotnet-depgraph [<solution|project|directory>] [options]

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
```

Without a path, the solution (preferred) or project in the current directory is used. Progress messages go to stderr,
so `-f json` can be piped safely.

| Exit code | Meaning                                                              |
|-----------|----------------------------------------------------------------------|
| 0         | success                                                              |
| 1         | error, e.g. failed restore or `--fail-on` without vulnerability data |
| 2         | a package has (at least) the `--fail-on` status                      |
| 130       | canceled with Ctrl+C                                                 |

The JSON, SVG and HTML files contain the full local paths of your projects and the URLs of your package feeds. Keep
that in mind before you publish them.

## How it works

1. `dotnet restore` (unless `--no-restore`)
2. `dotnet package list --include-transitive --format json` – plain, `--outdated` and `--vulnerable`
   (falls back to `dotnet list package` on SDKs before .NET 10). Referenced projects outside the
   solution are checked separately.
3. `obj/project.assets.json` of every project – the resolved graph with the edges between packages
   (per target framework) and project references.
4. `.nupkg.metadata` in the global packages folder – the feed each package was restored from.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md). Changes are listed in the [CHANGELOG.md](CHANGELOG.md).

## License

[MIT](LICENSE)
