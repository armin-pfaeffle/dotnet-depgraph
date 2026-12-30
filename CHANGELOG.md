# Changelog

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.2.0] - 2026-12-30

### Fixed

- Packages were shown as `up-to-date`, and `--fail-on vulnerable` succeeded, if no package source provides vulnerability
  data. They are now `unknown`, a warning is printed, and `--fail-on` exits with code 1.
- `--fail-on vulnerable` can no longer be combined with `--no-vulnerable`.

### Added

- Suggestions how to fix vulnerable packages: the way from the direct reference to the vulnerable package, and what to
  update. Shown in the table, the HTML page (click a suggestion to see the way in the graph) and as `fixes` in the JSON.
- Updates are classified as major, minor or patch, and direct references are separated from transitive packages.
- `--vulnerability-source` to take vulnerability data from another source, e.g. nuget.org.
- `summary.vulnerabilityCheck` in the JSON output.

## [0.1.0]

### Added

- Dependency graph for solutions and projects, including transitive NuGet packages.
- Status per package: `vulnerable`, `outdated`, `up-to-date` or `unknown`.
- Output as console tree table, JSON, static SVG and interactive HTML page.
- Filters `--max-depth` and `--exclude`, and `--fail-on` for use in CI.
