# Jellyfin CustomSearch plugin

A server plugin that supplies Jellyfin's search results through `IExternalSearchProvider`.

## Target
- Jellyfin server 12.4, .NET 10, C#.
- NuGet: `Jellyfin.Controller` and `Jellyfin.Model` 12.4.0, both with `<ExcludeAssets>runtime</ExcludeAssets>`.

## Commands
- Build: `dotnet build -c Release`
- Test: `dotnet test -c Release`
- Publish: `dotnet publish Jellyfin.Plugin.CustomSearch -c Release -o artifacts`

- Test server: `scripts/jellyfin-dev.sh` (port 8096, state in `.jellyfin-dev/`, gitignored)

## Environment
You are inside a Podman container with no Docker or Podman. Jellyfin 12.4 is at `/opt/jellyfin`.

## Layout
- `Jellyfin.Plugin.CustomSearch/Search/` provider, engine interface, engines
- `Jellyfin.Plugin.CustomSearch/Indexing/` library indexing
- `Jellyfin.Plugin.CustomSearch.Tests/` tests
- `docs/search-provider.md` how Jellyfin search works. Read before changing search code.

## Rules
- Check APIs against the Jellyfin `v12.4` tag, not from memory. Older examples (10.x) use different mechanisms.
- No reflection, no replacing core services, no patching jellyfin-web.
- Search must never hang or take down the server. Honour the cancellation token; put a timeout on any network call.
- The engine stays behind `ISearchEngine` so it can be swapped.
- Keep the template's analyzers on and warnings as errors.
- Do not log user IDs or search terms above Debug level.
- Keep `docs/query-examples.md` current when query syntax, searchable metadata, filters, or ranking change; examples must remain valid.
- Say what you verified and what you did not.
