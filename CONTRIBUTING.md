# Contributing

You need the .NET SDK version from [global.json](global.json) or newer (same major version).

```bash
dotnet build
dotnet test
dotnet format --verify-no-changes
```

CI runs the same three checks on Windows and Linux.

## Branches

- `main` contains released versions only.
- `develop` is the integration branch. Create feature branches from it and open pull requests against it.

Add user-visible changes to the *Unreleased* section of [CHANGELOG.md](CHANGELOG.md).

## Releasing

1. On `develop`, rename *Unreleased* in `CHANGELOG.md` to the new version, and set `<Version>` in
   `src/DotNetDependencyGraph/DotNetDependencyGraph.csproj`.
2. Merge `develop` into `main`.
3. Tag the commit on `main` and push the tag:

   ```bash
   git tag v0.1.0
   git push origin v0.1.0
   ```

The release workflow then tests, packs and creates the GitHub release with the NuGet package attached.

It also publishes to nuget.org if the repository variable `NUGET_USER` is set to a nuget.org profile name and a
[trusted publishing policy](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing) for `release.yml` exists there.
No API key has to be stored.
