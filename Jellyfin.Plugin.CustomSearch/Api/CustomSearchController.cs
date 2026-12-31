using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.CustomSearch.Indexing;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CustomSearch.Api;

/// <summary>
/// Diagnostic and maintenance endpoints for the CustomSearch plugin.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("CustomSearch")]
public sealed class CustomSearchController : ControllerBase
{
    private readonly ISearchEngine _engine;
    private readonly LibraryIndexService _indexService;

    /// <summary>
    /// Initializes a new instance of the <see cref="CustomSearchController"/> class.
    /// </summary>
    /// <param name="engine">The search engine.</param>
    /// <param name="indexService">The library index service.</param>
    public CustomSearchController(
        ISearchEngine engine,
        LibraryIndexService indexService)
    {
        _engine = engine;
        _indexService = indexService;
    }

    /// <summary>
    /// Gets the current index status and configuration.
    /// </summary>
    /// <returns>The status response.</returns>
    [HttpGet("Status")]
    public ActionResult<CustomSearchStatus> GetStatus()
    {
        var stats = _engine.GetStatistics();
        var config = Plugin.Instance?.Configuration;
        return new CustomSearchStatus(
            _engine.IsReady,
            config?.EnableSearchProvider ?? true,
            config?.IncludeEpisodes ?? false,
            _indexService.IsChangeWorkerRunning,
            _indexService.IsBuilding,
            _indexService.LastBuildError,
            _indexService.LastBuildTime,
            _indexService.LastBuildDuration?.TotalMilliseconds,
            stats.ItemCount,
            stats.WordPrefixCount,
            stats.GenreCount,
            stats.TagCount,
            stats.ActorCount,
            stats.GuestStarCount,
            stats.DirectorCount,
            stats.WriterCount,
            stats.ProducerCount,
            stats.ComposerCount,
            stats.StudioCount,
            stats.PersonCount,
            stats.TypeCount,
            stats.YearCount,
            stats.RuntimeCount,
            stats.OfficialRatingCount,
            stats.CountryCount,
            stats.LanguageCount,
            stats.AlbumCount,
            stats.ArtistCount,
            stats.TrackCount,
            stats.CollectionCount,
            stats.ProviderIdCount,
            stats.PostingEntryCount);
    }

    /// <summary>
    /// Rebuilds the search index immediately.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the rebuild finishes.</returns>
    [HttpPost("Rebuild")]
    public async Task<ActionResult> Rebuild(CancellationToken cancellationToken)
    {
        await _indexService.RebuildAsync(progress: null, cancellationToken).ConfigureAwait(false);
        return NoContent();
    }
}
