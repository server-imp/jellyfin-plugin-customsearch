using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.CustomSearch.Configuration;

/// <summary>
/// Plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginConfiguration"/> class.
    /// </summary>
    public PluginConfiguration()
    {
        EnableSearchProvider = true;
        EnableSimilarityProvider = true;
        IncludeEpisodes = false;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the CustomSearch provider serves search requests.
    /// </summary>
    public bool EnableSearchProvider { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the CustomSearch similar items provider is active.
    /// </summary>
    public bool EnableSimilarityProvider { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether episodes are indexed and returned by search.
    /// </summary>
    public bool IncludeEpisodes { get; set; }
}
