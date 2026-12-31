using System;
using System.Collections.Generic;
using System.Threading;

namespace Jellyfin.Plugin.CustomSearch.Search;

/// <summary>
/// Resolves per-user played state for indexed items.
/// </summary>
internal interface IUserPlayedStateResolver
{
    /// <summary>
    /// Gets the played state for the requested items and user.
    /// </summary>
    /// <param name="userId">The user identifier.</param>
    /// <param name="itemIds">The item identifiers to resolve.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A lookup containing the played state for the requested items, or <c>null</c>
    /// when the user cannot be resolved.
    /// </returns>
    IReadOnlyDictionary<Guid, bool>? GetPlayedStates(
        Guid userId,
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken);
}
