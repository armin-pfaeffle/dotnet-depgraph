# Changelog

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0]

### Added

- Dependency graph for solutions and projects, including transitive NuGet packages.
- Status per package: `vulnerable`, `outdated`, `up-to-date` or `unknown`.
- Output as console tree table, JSON, static SVG and interactive HTML page.
- Filters `--max-depth` and `--exclude`, and `--fail-on` for use in CI.
