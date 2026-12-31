# Building a search provider for Jellyfin 12.4

## Upgrading the template
The template still targets 10.11. Change:
- `.csproj`: `TargetFramework` to `net10.0`; both Jellyfin packages to `12.4.0`.
- `build.yaml`: `framework: "net10.0"`, `targetAbi: "12.4.0.0"`, new `guid`, `name`, `artifacts`.
- `Plugin.cs` must use the same GUID as `build.yaml`.

## How the server calls you
Source: `Emby.Server.Implementations/Library/Search/SearchManager.cs` and `Jellyfin.Api/Controllers/ItemsController.cs`.

- Provider classes in plugin assemblies are discovered and constructed automatically. Do not register the provider yourself.
- Constructor dependencies of your own (engine, index) must be registered as singletons in an `IPluginServiceRegistrator`.
- External and built-in SQL providers run in parallel. Non-empty external results win.
- SQL results are used if you return nothing, throw, or `CanSearch` is false, or if
  access filtering removes all your hits. You cannot force "no results". This
  also means invalid queries, over-complex queries, or valid queries with no
  matches fall back to Jellyfin's built-in search results.
- A slow provider delays every search. The server adds no timeout.
- Both `/Items?searchTerm=` and `/Search/Hints` use providers.
- `/Items` asks for 3x the page size and pages afterwards. A null limit is capped at 100.
- You receive the raw term. Trim and normalize it yourself.
- The server filters your IDs by user access. You must still honour item types, excluded types, media types and parent ID. Filter before applying the limit.
- `IncludeItemTypes`, when non-empty, overrides `ExcludeItemTypes`.
- `ParentId` means the whole subtree, and is often a library ID. Index both the ancestor IDs (`GetAncestorIds()`) and `ILibraryManager.GetCollectionFolders(item)`.

## Provider skeleton (not compiled; verify)
`IExternalSearchProvider` redeclares `SearchAsync` as a stream, so both versions must be implemented.

```csharp
public sealed class CustomSearchProvider : IExternalSearchProvider
{
    private readonly ISearchEngine _engine;

    public CustomSearchProvider(ISearchEngine engine) => _engine = engine;

    public string Name => "CustomSearch";

    public MetadataPluginType Type => MetadataPluginType.SearchProvider;

    public int Priority => 0; // lower runs first

    public bool CanSearch(SearchProviderQuery query)
        => _engine.IsReady && !string.IsNullOrWhiteSpace(query.SearchTerm);

    public async IAsyncEnumerable<SearchResult> SearchAsync(
        SearchProviderQuery query,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var hit in await _engine.SearchAsync(query, cancellationToken).ConfigureAwait(false))
        {
            yield return new SearchResult(hit.ItemId, hit.Score); // higher is better
        }
    }

    async Task<IReadOnlyList<SearchResult>> ISearchProvider.SearchAsync(
        SearchProviderQuery query,
        CancellationToken cancellationToken)
    {
        var results = new List<SearchResult>();
        await foreach (var result in SearchAsync(query, cancellationToken).ConfigureAwait(false))
        {
            results.Add(result);
        }

        return results;
    }
}
```

## Indexing
- Run it in an `IHostedService` registered by the registrator. Do not block startup.
- Initial load: `ILibraryManager.GetItemList`, skipping virtual items. Check that people and music artists are included.
- Updates: `ItemAdded`, `ItemUpdated`, `ItemRemoved`. Unsubscribe on stop.
- Report `IsReady = false` until the first build finishes, so SQL serves meanwhile.

## Install on a test server
Copy the plugin DLL (plus any third-party DLLs it needs, never Jellyfin's) into `<config>/plugins/CustomSearch/` and restart.

## Similar items providers
Source: `Emby.Server.Implementations/Library/SimilarItems/SimilarItemsManager.cs`.

- Plugin types implementing `ISimilarItemsProvider` are discovered and
  constructed by `ApplicationHost` along with the built-in providers. Local
  providers implement `ILocalSimilarItemsProvider` and return fully resolved
  `BaseItem` instances directly.
- `Supports(Type)` is checked against the concrete source item type. The manager
  passes `User`, `Limit`, `DtoOptions`, `ExcludeItemIds`, and `ExcludeArtistIds`
  in `SimilarItemsQuery`; providers must still honour the exclusions and limit.
- `Type` is `MetadataPluginType.LocalSimilarityProvider` for local providers;
  `Name` is used for ordering in each library's `SimilarItemProviders` /
  `SimilarItemProviderOrder` options, and `CacheDuration` enables optional file
  caching (use `null` for live in-memory results).
- The manager already excludes the source item and presentation-unique
  duplicates, then filters returned items by user library access. External
  results are sorted by provider order/position and score; local providers rely
  on their returned order.

## Plugin maintenance endpoints
`GET /CustomSearch/Status` and `POST /CustomSearch/Rebuild` require an elevated
Jellyfin account (`Policies.RequiresElevation`), so regular users cannot trigger
index rebuilds.
