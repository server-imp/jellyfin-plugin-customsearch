using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.CustomSearch.Indexing;

/// <summary>
/// Scheduled task that rebuilds the CustomSearch in-memory index.
/// </summary>
public sealed class RebuildSearchIndexTask : IScheduledTask
{
    private readonly LibraryIndexService _indexService;

    /// <summary>
    /// Initializes a new instance of the <see cref="RebuildSearchIndexTask"/> class.
    /// </summary>
    /// <param name="indexService">The library index service.</param>
    public RebuildSearchIndexTask(LibraryIndexService indexService)
    {
        _indexService = indexService;
    }

    /// <inheritdoc />
    public string Name => "Rebuild CustomSearch index";

    /// <inheritdoc />
    public string Key => "CustomSearchRebuildIndex";

    /// <inheritdoc />
    public string Description => "Rebuilds the in-memory CustomSearch search index from the current library.";

    /// <inheritdoc />
    public string Category => "Library";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        return _indexService.RebuildAsync(progress, cancellationToken);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return
        [
            new TaskTriggerInfo
            {
                Type = TaskTriggerInfoType.WeeklyTrigger,
                DayOfWeek = DayOfWeek.Sunday,
                TimeOfDayTicks = TimeSpan.FromHours(3).Ticks
            }
        ];
    }
}
