# Jellyfin CustomSearch

A Jellyfin 12.4 server plugin that supplies Jellyfin's search results through
`IExternalSearchProvider`, backed by a local in-memory search index. It does not
use an external search service.

## How it works

- Search is case- and accent-insensitive. Plain query words match every query
  word as the prefix of a word in the item name, original title, sort title,
  studios, actors, guest stars, or directors, in any order. Raw IMDb IDs such
  as `tt0133093` are automatically treated as `imdb:tt0133093`.
- Positive quoted title phrases must appear consecutively in the display title,
  original title, or sort title: `"dark knight"`.
- Structured criteria can be combined with title words and with each other, either
  as a criteria-only search or alongside a title query, for example:
  `genre:action,comedy tag:mission,secret agent,paris year:90s`.
  - `genre:` (or `genres:`) matches comma-separated genres; all listed genres are
    required. Genre and tag values match normalized word prefixes, so
    `genre:sci` matches `Science Fiction` and `tag:agent` matches `Secret Agent`.
    Common aliases such as `sci-fi`/`scifi` → `science fiction` and
    `rom-com`/`romcom` → `romantic comedy` are applied automatically.
  - `tag:` (or `tags:`) matches comma-separated tags; all listed tags are required.
  - `actor:`, `director:`, and `studio:` (with plural aliases) match people and
    studios. Full names use quotes (`actor:"tom hanks"`), while single name words
    work without quotes (`director:nolan`).
  - `type:` (or `types:`) filters by Jellyfin item type such as `type:movie` or
    `type:series`; comma-separated types are alternatives (`type:movie,series`).
    Episodes are excluded by default, including with `type:episode`, unless
    episode indexing is enabled and the index is rebuilt.
  - `year:` supports exact years (`1965`), inclusive ranges (`1965-1969`), decades
    (`90s` for 1990-1999, or `1990s`), comparisons (`year:>=2000`, `year:<1970`,
    `year:>2000`, `year:<=1999`), and comma-separated alternatives
    (`year:1999,2005`).
  - `rating:` filters by external user rating, using the same community rating
    (IMDb/TMDB) with Rotten Tomatoes critic-rating fallback used for ranking. It
    supports exact values (`rating:5`), inclusive ranges (`rating:7-9`),
    comparisons (`rating:>=5`, `rating:>5`, `rating:<=8`, `rating:<5`), and
    comma-separated alternatives (`rating:>=9,<5`). Unrated items do not match
    positive rating criteria.
  - `seen:` filters by the requesting user's played state. `seen:true` matches
    watched items and `seen:false` matches unwatched items (`yes`/`no`,
    `watched`/`unseen`, and the field aliases `watched:`, `played:`,
    `unseen:`, `unwatched:`, and `unplayed:` also work). Comma-separated values
    are alternatives, and `-seen:true` excludes watched items. Played state is
    read from Jellyfin user data at search time, not stored in the index.
  - `runtime:` filters by runtime in minutes (`runtime:90`, `runtime:90-120`,
    `runtime:>=180`, `runtime:<90`, comma-separated alternatives).
  - `officialrating:` (aliases: `parentalrating:`, `mpaa:`) filters by official
    rating such as `officialrating:pg-13`; comma-separated values are
    alternatives.
  - `writer:`, `producer:`, and `composer:` match additional people roles with
    the same name syntax as `actor:`. `person:` (or `people:`) matches people
    in any indexed role, and `gueststar:` matches guest stars specifically.
    `album:`, `artist:`, and `track:` match music metadata. `title:` restricts
    words to the display title.
  - `country:` (or `countries:`, `productionlocation:`) matches production
    countries or locations; common aliases such as `us`/`usa` → United States
    and `uk`/`gb` → United Kingdom are normalized.
  - `language:` matches original, audio, or subtitle languages;
    `audiolanguage:` and `sublanguage:`/`subtitlelanguage:` restrict to audio
    or subtitle streams. Common names and codes are normalized (`english`,
    `eng`, and `en` are equivalent).
  - `collection:` (or `collections:`, `boxset:`) matches collection/box set
    membership and names. Box set membership changes update the index.
  - `imdb:`, `tmdb:`, `tvdb:`, and `anidb:` match external provider IDs.
    `imdbid:`, `tmdbid:`, `tvdbid:`, `anidbid:`, and generic
    `providerid:imdb=tt0133093` forms are also accepted. A plain `tt0133093`
    token is automatically detected as an IMDb ID.
  - `sort:random` returns matching results in random order, including when a
    result limit is applied. `sort:year`, `sort:rating`, `sort:title`, and
    `sort:runtime` sort explicitly; append `-asc` or `-desc` for direction
    (year and rating default descending, title and runtime default ascending).
  - `any:(genre:horror genre:thriller)` is an explicit OR group. Groups contain
    criteria only, cannot be nested, and combine with other criteria using AND.
  - Positive quoted title phrases must appear consecutively (`"dark knight"`).
  - Name words, genres, tags, runtime, official rating, people roles, music
    metadata, and title-only words are searchable as criteria.
  - Prefix criteria with `-` to exclude matches: `-genre:horror`, `-tag:christmas`,
    `-year:90s`, `-type:series`, `-actor:nolan`, `-rating:<5`, `-seen:true`,
    `-runtime:<90`, `-officialrating:r`, `-title:trailer`, `-country:us`, `-language:eng`,
    `-person:nolan`, `-gueststar:cameo`, `-collection:matrix`, `-imdb:tt0133093`.
  - Exclude free-text matches with `-word` or `-"word phrase"`, for example
    `dark -rises` or `-“dark knight”` (using straight quotes: `-"dark knight"`).
  - Different criteria are combined with AND, and comma-separated values in a
    positive criterion are also combined with AND (except `type:`, `year:`,
    `rating:`, `seen:`, `runtime:`, `officialrating:`, `country:`, language
    criteria, and provider ID criteria, whose values are alternatives). Negated
    comma-separated values exclude items matching any listed value.
  - Use double quotes (or backslash-escape spaces) for values containing spaces:
    `tag:"secret agent"`, `genre:"science fiction"`, `tag:secret\ agent`.
  - Title words can appear before or after criteria; for example,
    `genre:action dark knight` and `dark knight year:90s` both work.
  - See [docs/query-examples.md](docs/query-examples.md) for terse, copy-pasteable examples.
  - All criteria are case- and accent-insensitive. Invalid or over-complex
    criteria produce no provider results. Because Jellyfin falls back to its
    built-in database search when an external provider returns an empty result
    set, such queries show Jellyfin's built-in results rather than a guaranteed
    empty page.
- Exact title matches rank above exact original-title matches, exact sort-name
  matches, title-prefix matches, and other field-aware word-prefix matches.
  Criteria-only searches rank by external user ratings (community ratings from
  metadata providers such as IMDb/TMDB, falling back to Rotten Tomatoes critic
  ratings when no community rating is available), with unrated items after
  rated items.
- Episodes are skipped during indexing and never returned in search results by
  default. Enable **Include episodes in the index** in the plugin settings; the
  index rebuilds automatically when that setting changes.
- The provider honours item type include/exclude filters, media type filters,
  parent subtree filters, result limits, and cancellation.
- Similar items (`/Items/{id}/Similar` and the "More Like This" UI) are served
  by a `CustomSearch` local similarity provider backed by the same index. It
  ranks same-type candidates by shared genres, tags, studios, directors, actors,
  guest stars, writers, producers, composers, collections, countries, languages,
  albums, artists, and tracks, with small bonuses for close production years and
  runtimes. It honours cancellation, result limits, and excluded item/artist IDs,
  and skips the source item. The provider is ordered through Jellyfin's library
  **Similar Items** settings and can be disabled in the plugin configuration.
- Searchable word prefixes, genres, tags, title words, music metadata, years,
  runtimes, official ratings, people names, countries, languages, collections,
  and provider IDs are indexed with inverted posting lists. Word prefixes use a shared trie, searches intersect the
  smallest candidate sets, and only the top results are retained, so narrow
  criteria queries avoid scanning the whole library. A search time budget
  (5 seconds by default) protects the server from runaway queries.
- `LibraryIndexService` builds the full index in the background after startup,
  retrying failed initial builds, and swaps new snapshots in atomically. Library
  events and collection membership changes are coalesced by item before being
  applied by a background worker, and build logs include item counts, posting
  counts, genre/tag/people/studio counts, and duration. Changing the
  **Include episodes** setting triggers an automatic rebuild. If the initial
  build fails, a later scheduled rebuild also starts the change worker; pending
  changes are capped and trigger a full rebuild if they overflow.
- A scheduled task named **Rebuild CustomSearch index** is available in Jellyfin's
  Dashboard. It rebuilds the index without taking search offline and runs weekly
  by default; it can also be triggered manually.
- Excessive query complexity is rejected safely (more than 16 title words, 16
  criteria, 32 values per criterion, or 1024 characters).
- Until the initial build finishes the engine reports `IsReady == false`, so
  `CanSearch` is false and Jellyfin's built-in database search serves searches
  meanwhile.
- The plugin configuration page in Jellyfin's Dashboard shows the complete search
  syntax reference, examples, live index status (including build state, last
  error, runtime, official rating, language, country, collection, provider-ID,
  and people counts), a rebuild button, and settings for enabling the search
  provider, enabling the similar items provider, and indexing episodes. The status and rebuild endpoints are
  `GET /CustomSearch/Status` and `POST /CustomSearch/Rebuild`; both require an
  elevated/admin account.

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

The xUnit test project covers matching, field-aware ranking, type/media/parent
filters, structured criteria, negation, quoted values and phrases, metadata
criteria (rating, runtime, official rating, people roles, guest stars, music,
title, countries, languages, collections, provider IDs and automatic IMDb ID
detection), `any:(...)` groups, sort modes, rating filtering and ranking, random
sorting, extended index statistics, updates/removals/snapshots, a 10,000-item
candidate-intersection test, concurrent search/update/rebuild consistency,
parser edge cases, timeout handling, cancellation/shutdown during rebuild,
build failure diagnostics, configuration-change rebuilds, similar-item
metadata ranking/type filtering/exclusions, and the not-ready case.

An end-to-end smoke test against the local dev server is available:

```bash
bash scripts/integration-test.sh
```

It requires a configured `.jellyfin-dev` state with the `test-media` library
(see below) and verifies provider discovery, custom search/filter queries, the
status/rebuild endpoints, and built-in search fallback when the provider is
disabled.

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
`manifest.json`, and publishes both as GitHub release assets. The release notes
and manifest changelog are generated from commit subjects since the previous
version tag (excluding version-bump commits).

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
with all state under `.jellyfin-dev/` (gitignored). Set
`CUSTOMSEARCH_SKIP_BUILD=1` to reuse the DLL already installed in
`.jellyfin-dev/`:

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
- `docs/query-examples.md` — copy-pasteable example queries

## License

GPLv3. See [LICENSE](LICENSE).
