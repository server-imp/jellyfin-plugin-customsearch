using System;
using System.Collections.Generic;
using System.Threading;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Resolves per-user played state from Jellyfin's user data store.
/// </summary>
internal sealed class UserPlayedStateResolver : IUserPlayedStateResolver
{
    private const int BatchSize = 500;

    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userDataManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<UserPlayedStateResolver> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="UserPlayedStateResolver"/> class.
    /// </summary>
    /// <param name="userManager">The user manager.</param>
    /// <param name="userDataManager">The user data manager.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="logger">The logger.</param>
    public UserPlayedStateResolver(
        IUserManager userManager,
        IUserDataManager userDataManager,
        ILibraryManager libraryManager,
        ILogger<UserPlayedStateResolver> logger)
    {
        _userManager = userManager;
        _userDataManager = userDataManager;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<Guid, bool>? GetPlayedStates(
        Guid userId,
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            return null;
        }

        var user = _userManager.GetUserById(userId);
        if (user is null)
        {
            return null;
        }

        var states = new Dictionary<Guid, bool>(itemIds.Count);
        foreach (var itemId in itemIds)
        {
            states[itemId] = false;
        }

        try
        {
            var batch = new List<BaseItem>(Math.Min(BatchSize, itemIds.Count));
            foreach (var itemId in itemIds)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var item = _libraryManager.GetItemById(itemId);
                if (item is null)
                {
                    continue;
                }

                batch.Add(item);
                if (batch.Count < BatchSize)
                {
                    continue;
                }

                LoadPlayedStates(batch, user, states, cancellationToken);
                batch.Clear();
            }

            if (batch.Count > 0)
            {
                LoadPlayedStates(batch, user, states, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unable to resolve user played state for search");
            return null;
        }

        return states;
    }

    private void LoadPlayedStates(
        IReadOnlyList<BaseItem> items,
        Jellyfin.Database.Implementations.Entities.User user,
        Dictionary<Guid, bool> states,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var userData = _userDataManager.GetUserDataBatch(items, user);
        foreach (var pair in userData)
        {
            states[pair.Key] = pair.Value is not null && pair.Value.Played;
        }
    }
}
