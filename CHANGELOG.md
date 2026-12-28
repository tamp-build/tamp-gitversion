# Changelog

All notable changes to `Tamp.GitVersion` are documented in this file.

The format follows [Keep a Changelog 1.1.0](https://keepachangelog.com/en/1.1.0/), and the project follows [Semantic Versioning 2.0.0](https://semver.org/).

Pre-1.0 versions may break public API freely between minor versions; the `0.x` line is intentionally a stabilization run.

## [Unreleased]

## [0.3.1] - 2026-12-28 - `[GitVersion]` works on feature, release and hotfix branches

### Fixed

- **`[GitVersion]` failed on every feature, release and hotfix branch** (#18). GitVersion prints `BuildMetaData` as a JSON number on those branches and as `null` on `main` and `develop`; `GitVersionInfo.BuildMetaData` is a string, and the reader refused the number. No target ran: the build stopped with `failed to parse JSON output ... The JSON value could not be converted to System.String. Path: $.BuildMetaData`. Every 6.x tool is affected, and so are a detached HEAD and a branch whose name matches no GitVersion branch rule. The property stays a `string?` and now holds the number as text (`"3"`). The other fields were compared with the output of GitVersion 6.0.0 and 6.8.2, and their types are right.

- **The install hint led to GitVersion 7, which this package cannot run** (#19). Since 2026-11-17 `dotnet tool install -g GitVersion.Tool` installs GitVersion 7, and that rejects the arguments this package passes. The hint, the README and the XML docs now say `dotnet tool install -g GitVersion.Tool --version "6.*"`.

- **A GitVersion 7 tool is now named as the problem** (#19). `[GitVersion]` used to repeat the tool's `Could not parse command line parameter 'json'`, or on Windows, where GitVersion 7 is installed as a `.cmd` file, said only that the system cannot find the file. It now says that the tool is GitVersion 7 or later, that this package supports 6.x, and how to install that.

### Changed

- **`[GitVersion]` refuses GitVersion 7 with `GITVERSION_ARGUMENT_PARSER_VERSION=v6` set** (#19). That variable makes GitVersion 7.0 accept the arguments, but `PreReleaseTag` and `CommitsSinceVersionSource` were then `null` and `PreReleaseLabel` held a different value (`x.1` instead of `x`), without any error.

### After upgrading

If GitVersion 7 is installed, run `dotnet tool uninstall -g GitVersion.Tool` and then `dotnet tool install -g GitVersion.Tool --version "6.*"`. If you use `GitVersion.Run` with `[NuGetPackage("GitVersion.Tool")]`, give the attribute a 6.x `Version`: `GitVersion.Run` only builds the command line and cannot check the tool.

## [0.3.0] - 2026-11-20 - .NET 11 in, .NET 8 and .NET 9 out

### Changed

- **Multi-targets `net10.0;net11.0`** instead of `net8.0;net9.0;net10.0` ([ADR 0015](https://github.com/tamp-build/tamp/blob/main/docs/adr/0015-target-framework-strategy.md)). .NET 11 shipped 2026-11-10 and .NET 8 and .NET 9 reached end of support the same day; the rule is to add a TFM the day a release ships and drop one the day Microsoft ends its support. `global.json` pins SDK 11.0.100.

  **If you target `net8.0` or `net9.0`, stay on the previous version** — this one carries no assets your project can resolve.

- **`Tamp.*` pinned to 1.21.0**, which carries a SARIF fix worth knowing about if this project's output is read as evidence: before 1.21.0, a SARIF result whose scanner omitted `level` was read as `none` — the least severe value — instead of the declared `warning`, on every runtime before net11 ([tamp#166](https://github.com/tamp-build/tamp/issues/166)).

- **Publishing moved to nuget.org trusted publishing (OIDC).** The `tamp_nuget_api_key` org secret expired 2026-11-01 along with every other pre-2026-08-17 nuget.org key. The publish job now mints a short-lived key from its own OIDC token, so there is no long-lived credential to rotate or leak.

## [0.2.1] — 2026-09-27

- Package now ships XML documentation files (`.xml`) alongside the assembly, so consumers get IntelliSense and API docs. (Mirrors [tamp-build/tamp#3](https://github.com/tamp-build/tamp/pull/50).)

## [0.2.0] — pending — `[GitVersion]` value-injection attribute + `GitVersionInfo` result type (TAM-118)

### Added

- **`[GitVersion]` attribute** on `Tamp.GitVersion.V6.GitVersionAttribute` —
  `ValueInjection` attribute that populates a `GitVersionInfo`-typed member
  by invoking the GitVersion 6.x CLI at bind time, capturing JSON output,
  and parsing into a strongly-typed record. Parallels the existing
  `[Solution]` / `[GitRepository]` / `[NuGetPackage]` injection surface.

  ```csharp
  class Build : TampBuild
  {
      [GitVersion] readonly GitVersionInfo Version = null!;

      Target Image => _ => _.Executes(() =>
          Docker.Build(s => s.SetTag($"myapp:{Version.SemVer}-{Version.ShortSha}")));
  }
  ```

  Optional attribute properties:
  - **`Executable`** — override the CLI name (default: autoprobe
    `dotnet-gitversion` then `gitversion`).
  - **`WorkingDirectory`** — run in a directory other than the build's
    current working directory.
  - **`NoFetch`** — defaults `true` so bind time doesn't hit the network;
    set `false` if your build needs GitVersion to fetch tags.
  - **`TimeoutSeconds`** — defaults 30s. Bump for unusually large repos.

- **`GitVersionInfo` record** — typed result with the canonical GitVersion
  6.x output fields: Major/Minor/Patch, MajorMinorPatch, SemVer,
  FullSemVer, AssemblySemVer, InformationalVersion, BranchName /
  EscapedBranchName / Sha / ShortSha, PreReleaseTag family,
  CommitsSinceVersionSource, UncommittedChanges, CommitDate, plus a
  `Raw` dictionary that captures any fields the upstream CLI adds in
  patch versions.

### Why

HoldFast canary friction batch #17 (2026-05-13). Adopters expected
`[GitVersion]` to exist parallel to `[Solution]` / `[GitRepository]` —
the existing 0.1.x package shipped CLI-only, so adopters wrote
speculative code against a non-existent injection surface, found nothing,
and backed out to a short-SHA tag. 0.2.0 ships the missing surface so the
most common adoption case (image-tag = SemVer + ShortSha from git history)
is a single declaration.

### Executable resolution

Autoprobe order:
1. `Executable` attribute property if set.
2. `dotnet-gitversion` on PATH (canonical install via
   `dotnet tool install -g GitVersion.Tool --version "6.*"`).
3. `gitversion` on PATH (legacy / Chocolatey install).

If none resolve, the binder throws `InvalidOperationException` with the
install hint. Combined with Tamp.Core 1.9.0's `tolerateInjectionFailures`
mode for `--list` (HoldFast friction #20), `tamp --list` still works when
GitVersion isn't yet installed.

### Tests

18 new tests in `GitVersionAttributeTests` — JSON-to-record parsing
across the full canonical output schema, tolerance for informational
preamble lines, error wrapping (no-JSON, malformed-JSON), unknown-field
capture in the `Raw` dictionary, PATH probing heuristic, attribute
default values, `GetValue` type-guard. Subprocess invocation itself is
covered by the existing integration test project.

## [0.1.1] — 2026-05-11

### Added — TAM-161

- Object-init overloads on every GitVersion wrapper (TAM-161 satellite fanout). `GitVersion.Run` now accepts `(Tool, GitVersionSettings)` alongside the existing `(Tool, Action<GitVersionSettings>)` configurer form. Both styles produce byte-equal `CommandPlan`s. Fluent stays canonical in docs; object-init is available for consumers who prefer the C# initializer shape.
