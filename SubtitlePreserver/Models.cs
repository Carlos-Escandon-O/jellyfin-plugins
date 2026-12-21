using System;

namespace Jellyfin.Plugin.SubtitlePreserver;

/// <summary>Información de una pista de subtítulos.</summary>
public class SubtitleInfo
{
    public Guid Id { get; set; }
    public string? Language { get; set; }
    public bool IsExternal { get; set; }
    public bool DefaultTrack { get; set; }
}

/// <summary>Contexto de reproducción para el que se pide el preservador de subtítulos.</summary>
public class PlaybackContext
{
    public Guid MediaId { get; set; }
    public string? SelectedLanguage { get; set; }
    public bool ForceNative { get; set; }
}

/// <summary>Respuesta del endpoint GET /SubtitlePreserver/info.</summary>
public class SubtitlePreserverInfoResponse
{
    public bool HasNativeSubtitles { get; set; }
    public Guid? CurrentSubtitleTrackId { get; set; }
    public SubtitleInfo? NativeSubtitle { get; set; }
}

/// <summary>Payload del endpoint POST /SubtitlePreserver/preserve.</summary>
public class PreserveRequest
{
    public Guid MediaId { get; set; }
    public string? SelectedLanguage { get; set; }
    public bool ForceNative { get; set; }
}

/// <summary>Respuesta del endpoint POST /SubtitlePreserver/preserve.</summary>
public class PreserveResponse
{
    public bool Success { get; set; }
    public Guid? TrackSelected { get; set; }
}
