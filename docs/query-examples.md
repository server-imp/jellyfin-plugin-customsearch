# Query examples

Copy-paste examples for Jellyfin search. Plain words match word prefixes in
item name, original title, sort title, actors, directors, and studios. Clauses
combine with AND. Episodes are never returned.

## Plain text

| Query | Demonstrates |
| --- | --- |
| `dark knight` | Multiple words in any order; each may match a prefix |
| `kni` | Word-prefix match (`Knight`) |
| `amelie` | Case- and accent-insensitive match (`Amélie`) |
| `nolan` | Actors, directors, and studios are searchable as plain text |
| `the matrix` | Original and sort titles are searchable |
| `the dark knight` | Exact title ranks above title-prefix and other matches |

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
| `sort:random` | Randomize result order |

## Exclusions

| Query | Demonstrates |
| --- | --- |
| `-genre:horror` | Exclude a genre |
| `-tag:christmas` | Exclude a tag |
| `-year:90s` | Exclude a decade |
| `-type:series` | Exclude an item type |
| `-actor:nolan` | Exclude a person or studio (`director:`, `studio:` too) |
| `-rating:<5` | Exclude items matching a rating expression |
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
| `rating:>=7 genre:action sort:random` | Rating filter with random result order |

## Notes

- Title words can appear before or after criteria; criteria can be used alone.
- Positive `genre:` and `tag:` values require every comma-separated value;
  `type:`, `year:`, and `rating:` values are alternatives. Negated values
  exclude any match. Unrated items do not match positive `rating:` criteria.
- Field names accept plurals: `genres:`, `tags:`, `types:`, `actors:`,
  `directors:`, `studios:`.
- Common aliases: `sci-fi`/`scifi` → `Science Fiction`,
  `rom-com`/`romcom` → `Romantic Comedy`, `kid`/`kids` → `Family`,
  `cartoon`/`cartoons` → `Animation`. Type aliases include `show`/`tv show` →
  series, `box set` → boxset, plus Jellyfin item type names.
- Plain words do not search genres or tags; use `genre:` or `tag:`.
- Invalid criteria return no results, and episodes are excluded even with
  `type:episode`.
- Limits: 16 title words, 16 criteria, 32 values per criterion, 1024 characters.
