using Jellyfin.Plugin.CustomSearch.Indexing;
using Jellyfin.Plugin.CustomSearch.Search;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jellyfin.Plugin.CustomSearch;

/// <summary>
/// Registers the plugin's services with Jellyfin.
/// </summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<IUserPlayedStateResolver, UserPlayedStateResolver>();
        serviceCollection.AddSingleton<ISearchEngine>(
            provider => new InMemorySearchEngine(provider.GetRequiredService<IUserPlayedStateResolver>()));
        serviceCollection.AddSingleton<LibraryIndexService>();
        serviceCollection.AddSingleton<IHostedService>(
            provider => provider.GetRequiredService<LibraryIndexService>());
        serviceCollection.AddSingleton<IScheduledTask, RebuildSearchIndexTask>();
    }
}
