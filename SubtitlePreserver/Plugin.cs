using System;
using System.Collections.Concurrent;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SubtitlePreserver;

/// <summary>
/// Preservador de subtítulos nativos para iPhone: expone endpoints para consultar
/// la pista nativa de un item y para forzar la selección de esa pista.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>
{
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<Plugin> _logger;
    public static ConcurrentDictionary<Guid, Guid> SelectedTracks { get; } = new();


    public static Plugin? Instance { get; private set; }

    public Plugin(
        IServerApplicationPaths applicationPaths,
        IXmlSerializer xmlSerializer,
        ILibraryManager libraryManager,
        ILogger<Plugin> logger)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    public override string Name => "SubtitlePreserver";

    public override string Description => "Preserva las pistas de subtítulos nativos en la app iPhone.";

    public override Guid Id => Guid.Parse("a1b2c3d4-e5f6-4a57-b8c9-d0e1f2a3b4c5");

    /// <summary>Guarda la pista seleccionada para un mediaId.</summary>
    public void SetSelectedTrack(Guid mediaId, Guid trackId)
    {
        SelectedTracks[mediaId] = trackId;
    }

    /// <summary>Intenta obtener la pista seleccionada previamente para un mediaId.</summary>
    public bool TryGetSelectedTrack(Guid mediaId, out Guid trackId)
        => SelectedTracks.TryGetValue(mediaId, out trackId);
}
