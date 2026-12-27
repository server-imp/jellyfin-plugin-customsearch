# Jellyfin CustomSearch

A Jellyfin 12.4 server plugin that supplies Jellyfin's search results through
`IExternalSearchProvider`, backed by a local in-memory search index. It does not
use an external search service.

## How it works

- Search is case- and accent-insensitive.
- Every query word must match the prefix of a word in an item's name, in any order
  (for example, `knight dark` finds `The Dark Knight`).
- Structured criteria can be combined with title words and with each other, either
  as a criteria-only search or alongside a title query, for example:
  `genre:action,comedy tag:mission,secret agent,paris year:90s`.
  - `genre:` (or `genres:`) matches any comma-separated genre on the item.
  - `tag:` (or `tags:`) matches any comma-separated tag on the item; unquoted tag
    values may contain spaces.
  - `year:` matches an exact year (`1965`), an inclusive range (`1965-1969`), or
    a decade (`90s` for 1990-1999, or `1990s`).
  - Different criteria are combined with AND, and comma-separated values within a
    criterion are also combined with AND: `genre:action,comedy` requires both
    genres, and `tag:mission,secret agent,paris` requires all three tags. A
    repeated criterion must also match.
  - Genre, tag, and year criteria are case- and accent-insensitive. Invalid
    criteria return no results.
- Exact title matches rank above title-prefix matches, which rank above other
  word-prefix matches.
- Episodes are skipped during indexing and never returned in search results.
- The provider honours item type include/exclude filters, media type filters,
  parent subtree filters, result limits, and cancellation.
- Title word prefixes, genres, tags, and years are indexed with inverted posting
  lists. Searches intersect the smallest candidate sets and keep only the top
  results, so narrow criteria queries avoid scanning the whole library.
- `LibraryIndexService` builds the full index in the background after startup,
  retrying failed initial builds, and swaps new snapshots in atomically. Library
  events are queued and coalesced by item before being applied by a background
  worker.
- A scheduled task named **Rebuild CustomSearch index** is available in Jellyfin's
  Dashboard. It rebuilds the index without taking search offline and runs weekly
  by default; it can also be triggered manually.
- Excessive query complexity is rejected safely (more than 16 title words, 16
  criteria, 32 values per criterion, or 1024 characters).
- Until the initial build finishes the engine reports `IsReady == false`, so
  `CanSearch` is false and Jellyfin's built-in database search serves searches
  meanwhile.

## Requirements

- Jellyfin Server 12.4
- .NET 10 SDK (10.x)
- ffmpeg is only needed to regenerate the test media in `test-media/`

## Build

```bash
dotnet build -c Release
```

The plugin project keeps the template's analyzers enabled with warnings treated as
errors.

## Test

```bash
dotnet test -c Release
```

The xUnit test project covers matching, ranking, type/media/parent filters,
genre/tag/year criteria, index updates/removals/snapshots, a 10,000-item
candidate-intersection test, cancellation, and the not-ready case.

## Publish

```bash
dotnet publish Jellyfin.Plugin.CustomSearch -c Release -o artifacts
```

This produces `artifacts/Jellyfin.Plugin.CustomSearch.dll`. Jellyfin's assemblies
are compile-only (`ExcludeAssets>runtime</ExcludeAssets>`), so no Jellyfin DLLs
are included in the output.

## Install through a Jellyfin plugin repository

Pushing a version tag such as `v1.0.0.0` runs
`.github/workflows/publish.yaml`, which builds the plugin, packages
`Jellyfin.Plugin.CustomSearch_<version>.zip`, generates a matching checksummed
`manifest.json`, and publishes both as GitHub release assets.

Add this URL as a plugin repository in Jellyfin (**Dashboard → Plugins →
Repositories**):

```text
https://github.com/server-imp/jellyfin-plugin-customsearch/releases/latest/download/manifest.json
```

Then refresh the catalog, install **CustomSearch** under **General**, and restart
Jellyfin when prompted. The tag version must match the version in both `build.yaml`
and `Directory.Build.props`; the release workflow fails if they differ.

To cut a new release, update the version in `build.yaml` and
`Directory.Build.props`, commit, create an annotated tag such as `v1.0.0.0`, and
push the commit and tag:

```bash
git push --follow-tags
```

## Install manually

1. Create a `CustomSearch` folder in your Jellyfin server's plugins directory
   (for example `~/.local/share/jellyfin/plugins/CustomSearch/` on a default
   Linux install, or `.jellyfin-dev/data/plugins/CustomSearch/` for the local dev
   server described below).
2. Copy `artifacts/Jellyfin.Plugin.CustomSearch.dll` into that folder.
3. Restart Jellyfin.
4. Confirm the server log contains a line like:

   ```text
   Registered 1 external search providers: CustomSearch (priority 0). Fallback providers: Database (priority 100)
   ```

No third-party runtime DLLs are required by this plugin.

## Local development server

`scripts/jellyfin-dev.sh` builds and publishes the plugin, copies the DLL into
`.jellyfin-dev/data/plugins/CustomSearch/`, and runs Jellyfin 12.4 on port 8096
with all state under `.jellyfin-dev/` (gitignored):

```bash
bash scripts/jellyfin-dev.sh
```

Small ffmpeg-generated test videos live in `test-media/`, including
`The Dark Knight (2008).mp4`. Add `test-media/` as a Movies library, let the scan
finish, and search for `knight dark`; the result includes `The Dark Knight`.

The first run can be configured through the `/Startup/*` API (or the web setup
wizard when using the browser UI), after which you can authenticate through
`/Users/AuthenticateByName` and query `/Items?searchTerm=...` or
`/Search/Hints?searchTerm=...`.

## Project layout

- `Jellyfin.Plugin.CustomSearch/Search/` — search engine interface, in-memory
  engine, search index model, and external search provider
- `Jellyfin.Plugin.CustomSearch/Indexing/` — background library indexing service
  and scheduled index rebuild task
- `Jellyfin.Plugin.CustomSearch/PluginServiceRegistrator.cs` — DI service
  registration
- `Jellyfin.Plugin.CustomSearch.Tests/` — xUnit tests
- `docs/search-provider.md` — notes on Jellyfin 12.4 search provider behaviour

## License

GPLv3. See [LICENSE](LICENSE).
