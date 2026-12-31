# Query examples

Copy-paste examples for Jellyfin search. Plain words match word prefixes in
item name, original title, sort title, actors, guest stars, directors, and
studios. Clauses combine with AND. Episodes are excluded by default (enable them
in the plugin settings to include episodes; the index rebuilds automatically).
A raw IMDb ID such as `tt0133093` is automatically treated as `imdb:tt0133093`.

## Plain text

| Query | Demonstrates |
| --- | --- |
| `dark knight` | Multiple words in any order; each may match a prefix |
| `kni` | Word-prefix match (`Knight`) |
| `amelie` | Case- and accent-insensitive match (`Amélie`) |
| `nolan` | Actors, directors, and studios are searchable as plain text |
| `the matrix` | Original and sort titles are searchable |
| `the dark knight` | Exact title ranks above title-prefix and other matches |
| `"dark knight"` | Quoted phrase must appear consecutively in a title field |

## Criteria

| Query | Demonstrates |
| --- | --- |
| `genre:action` | Criteria-only search; external user-rated items rank first (community rating, then critic rating) |
| `genre:action,comedy` | Requires both genres |
| `genre:sci` | Genre word-prefix (`Science Fiction`) |
| `genre:sci-fi` | Alias (`scifi`, `rom-com`, `romcom`, `kids`, `cartoon` also work) |
| `tag:mission,secret agent,paris` | Requires all tags; comma-separated values may contain spaces |
| `tag:"secret agent"` | Quoted value with spaces (`tag:secret\ agent` also works) |
| `tag:agent` | Tag word-prefix (`Secret Agent`) |
| `actor:"tom hanks"` | Full actor name |
| `actor:hanks` | Single actor name word |
| `director:nolan` | Director name |
| `studio:"warner bros"` | Studio name with spaces (`studio:a24` works too) |
| `writer:"jane doe"` | Writer name (`writer:jane` also works) |
| `producer:smith` | Producer name (`producers:` also works) |
| `composer:zimmer` | Composer name (`composers:` also works) |
| `album:"dark side"` | Album name (word-prefix match) |
| `artist:floyd` | Artist name (word-prefix match) |
| `track:money` | Audio track name (word-prefix match) |
| `country:us` | Production country (`countries:`, `productionlocation:`; aliases like `us`→United States) |
| `country:"united states"` | Normalized production country name |
| `language:english` | Original, audio, or subtitle language (`eng`/`en` also work) |
| `language:eng,fre` | Either language |
| `audiolanguage:eng` | Audio stream language |
| `sublanguage:fre` | Subtitle stream language (`subtitlelanguage:` also works) |
| `person:reeves` | Person in any role: actor, director, writer, producer, composer, or guest star |
| `person:"lana wachowski"` | Full person name across any role (`people:` also works) |
| `gueststar:cameo` | Guest star name |
| `collection:"dark knight"` | Collection/box set membership or name (`boxset:` also works) |
| `imdb:tt0133093` | IMDb provider ID (`imdbid:` also works) |
| `tmdb:603` | TMDb provider ID (`tmdbid:` also works) |
| `tvdb:12345` | TheTVDB provider ID (`tvdbid:` also works) |
| `providerid:imdb=tt0133093` | Generic provider ID criterion (`providerids:` also works) |
| `tt0133093` | IMDb ID detected automatically without `imdb:` |
| `title:"dark knight"` | Require words in the display title only |
| `type:movie` | Item type (`show` also matches series) |
| `type:movie,series` | Either type |
| `year:1999` | Exact year |
| `year:1965-1969` | Inclusive range |
| `year:90s` | Decade (`1990s` also works) |
| `year:>=2000` | Comparison (`>`, `<=`, `<` also work) |
| `year:1999,2005` | Either year |
| `rating:8` | Exact external rating (community rating, then critic-rating fallback) |
| `rating:>=7` | Minimum rating (`>`, `<=`, `<` also work) |
| `rating:7-9` | Inclusive rating range |
| `rating:>=9,<5` | Either rating expression |
| `seen:true` | Items the current user has watched |
| `seen:false` | Items the current user has not watched |
| `unseen:true` | Alias for `seen:false` (`watched:`, `played:`, `unwatched:`, `unplayed:` also work) |
| `seen:true,false` | Either played state |
| `runtime:90` | Exact runtime in minutes |
| `runtime:90-120` | Inclusive runtime range |
| `runtime:>=180` | Minimum runtime (`>`, `<=`, `<` also work) |
| `officialrating:pg-13` | Official rating (`parentalrating:`, `mpaa:`, `officialrating:pg13` also work) |
| `sort:year` | Newest first (`sort:year-asc` reverses) |
| `sort:rating` | Highest rated first (`sort:rating-asc` reverses) |
| `sort:title` | Title ascending (`sort:title-desc` / `sort:name` also work) |
| `sort:runtime` | Shortest first (`sort:runtime-desc` reverses) |
| `sort:random` | Randomize result order |
| `any:(genre:horror genre:thriller)` | Match either criterion in an OR group |

## Exclusions

| Query | Demonstrates |
| --- | --- |
| `-genre:horror` | Exclude a genre |
| `-tag:christmas` | Exclude a tag |
| `-year:90s` | Exclude a decade |
| `-type:series` | Exclude an item type |
| `-actor:nolan` | Exclude a person or studio (`director:`, `studio:` too) |
| `-writer:doe` | Exclude a writer (`producer:`, `composer:` too) |
| `-rating:<5` | Exclude items matching a rating expression |
| `-seen:true` | Exclude watched items (`-unseen:true` excludes unwatched items) |
| `-runtime:<90` | Exclude items matching a runtime expression |
| `-officialrating:r` | Exclude an official rating |
| `-album:"dark side"` | Exclude an album (`artist:`, `track:` too) |
| `-country:us` | Exclude a production country |
| `-language:eng` | Exclude a language (audio, subtitle, or original) |
| `-person:nolan` | Exclude a person in any role |
| `-gueststar:cameo` | Exclude a guest star |
| `-collection:matrix` | Exclude collection/box set membership |
| `-imdb:tt0133093` | Exclude a provider ID (`tmdb:`, `tvdb:`, `providerid:` too) |
| `-title:trailer` | Exclude title words |
| `-genre:horror,thriller` | Exclude either listed value |
| `dark -rises` | Exclude a free-text word or prefix |
| `-"dark knight"` | Exclude a free-text phrase |

## Combinations

| Query | Demonstrates |
| --- | --- |
| `genre:action dark knight` | Title words after a criterion |
| `dark knight year:2000-2010 -rises` | Title, year range, and free-text exclusion |
| `genre:action,comedy year:90s -tag:christmas` | Criteria, alternatives, and exclusion |
| `tag:"secret agent" actor:reeves genre:action -year:2020s` | Mixed metadata criteria |
| `type:movie genre:action,comedy year:90s` | Criteria-only filters |
| `type:movie runtime:<120 officialrating:pg-13` | Runtime and official rating filters |
| `any:(genre:horror genre:thriller) year:>=2000` | OR group combined with AND |
| `title:"dark knight" -rises` | Positive phrase with exclusion |
| `rating:>=7 genre:action sort:random` | Rating filter with random result order |
| `genre:action seen:false` | Unwatched action items for the current user |
| `studio:a24 year:>=2010 sort:year-desc` | Criteria with explicit sorting |
| `genre:action sort:rating` | Criteria-only ranking by rating |
| `imdb:tt0133093` | Exact lookup by IMDb ID |
| `tt0133093` | Exact lookup by raw IMDb ID |
| `country:us language:english person:reeves` | Combined country, language, and person criteria |
| `collection:"dark knight" type:movie -gueststar:cameo` | Collection membership with type and exclusion |

## Notes

- Title words can appear before or after criteria; criteria can be used alone.
- Positive `genre:`, `tag:`, `person:`, `gueststar:`, and `collection:` values
  require every comma-separated value; `type:`, `year:`, `rating:`, `seen:`,
  `runtime:`, `officialrating:`, `country:`, language criteria, and provider ID
  criteria values are alternatives. Negated values exclude any match. Unrated
  items do not match positive `rating:` criteria.
- `seen:` uses the requesting user's played state from Jellyfin user data.
  Seen criteria require a resolvable user context; otherwise the query produces
  no provider results. `seen:true`, `seen:yes`, `seen:watched`, and `seen:1` mean
  played; `seen:false`, `seen:no`, `seen:unseen`, and `seen:0` mean unplayed.
  The fields `watched:`/`played:` are aliases for `seen:`, and
  `unseen:`/`unwatched:`/`unplayed:` invert the value.
- Language names and common codes are normalized (`english`, `eng`, and `en` are
  equivalent); country aliases such as `us`→United States and `uk`→United
  Kingdom are normalized as well.
- A plain unquoted token of `tt` followed by 7–10 digits is detected as an IMDb
  provider ID, so `tt0133093` works without `imdb:`.
- `any:(...)` combines its criteria with OR. Groups contain criteria only,
  cannot be nested, and still combine with other criteria using AND.
- Field names accept plurals: `genres:`, `tags:`, `types:`, `actors:`,
  `directors:`, `studios:`, `writers:`, `producers:`, `composers:`,
  `officialratings:`, `runtimes:`, `albums:`, `artists:`, `tracks:`, `titles:`,
  `countries:`, `productionlocations:`, `languages:`, `audiolanguages:`,
  `sublanguages:`, `subtitlelanguages:`, `people:`, `gueststars:`,
  `collections:`, `boxsets:`, `imdbids:`, `tmdbids:`, `tvdbids:`, `anidbids:`,
  `providerids:`, `watched:`, `played:`, `unseen:`, `unwatched:`, `unplayed:`.
- Common aliases: `sci-fi`/`scifi` → `Science Fiction`,
  `rom-com`/`romcom` → `Romantic Comedy`, `kid`/`kids` → `Family`,
  `cartoon`/`cartoons` → `Animation`. Type aliases include `show`/`tv show` →
  series, `box set` → boxset, plus Jellyfin item type names.
- Plain words do not search genres, tags, people roles, music metadata, runtime,
  official ratings, countries, languages, collections, or provider IDs; use the
  corresponding criteria. (Guest star names remain searchable as plain words.)
- Invalid or over-complex queries produce no provider results, so Jellyfin falls
  back to its built-in database search. Episodes are excluded even with
  `type:episode` unless episode indexing is enabled.
- Limits: 16 title words, 16 criteria (including criteria inside `any:` groups),
  32 values per criterion, 1024 characters.
