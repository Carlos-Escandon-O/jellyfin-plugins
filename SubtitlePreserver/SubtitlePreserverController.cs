using System;
using System.Collections;
using System.Linq;
using System.Net;
using System.Net.Mime;
using Jellyfin.Database.Implementations.Entities;
using Microsoft.AspNetCore.Http;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Jellyfin.Plugin.SubtitlePreserver;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.SubtitlePreserver.Api;

/// <summary>
/// Controlador de API para el plugin SubtitlePreserver.
/// </summary>
[ApiController]
[Route("SubtitlePreserver")]
[Produces(MediaTypeNames.Application.Json)]
public class SubtitlePreserverController : ControllerBase
{
    private readonly ILogger<SubtitlePreserverController> _logger;
    private readonly ILibraryManager _libraryManager;

    public SubtitlePreserverController(
        ILibraryManager libraryManager,
        ILogger<SubtitlePreserverController> logger)
    {
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <summary>GET /SubtitlePreserver/info?mediaId=...</summary>
    [HttpGet("info")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult<SubtitlePreserverInfoResponse> GetInfo([FromQuery] Guid? mediaId)
    {
        if (mediaId is null || mediaId.Value == Guid.Empty)
        {
            return Ok(new SubtitlePreserverInfoResponse
            {
                HasNativeSubtitles = false,
                CurrentSubtitleTrackId = null,
                NativeSubtitle = null
            });
        }

        var item = _libraryManager.GetItemById(mediaId.Value);
        if (item is null)
        {
            return NotFound();
        }

        var response = BuildInfo(item);
        return Ok(response);
    }

    /// <summary>POST /SubtitlePreserver/preserve</summary>
    [HttpPost("preserve")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<PreserveResponse> Preserve([FromBody] PreserveRequest request)
    {
        if (request is null || request.MediaId == Guid.Empty)
        {
            return BadRequest(new PreserveResponse { Success = false, TrackSelected = null });
        }

        var item = _libraryManager.GetItemById(request.MediaId);
        if (item is null)
        {
            return NotFound(new PreserveResponse { Success = false, TrackSelected = null });
        }

        var tracks = GetSubtitleTracks(item);
        if (tracks is null || tracks.Count == 0)
        {
            _logger.LogWarning("[SubtitlePreserver] No hay pistas de subtítulos para {MediaId}", request.MediaId);
            return Ok(new PreserveResponse { Success = false, TrackSelected = null });
        }

        Guid? selectedTrackId = null;

        if (request.ForceNative)
        {
            var native = tracks.FirstOrDefault(t => !t.IsExternal);
            if (native is not null)
            {
                selectedTrackId = native.Id;
            }
            else
            {
                var defaultTrack = tracks.FirstOrDefault(t => t.DefaultTrack);
                if (defaultTrack is not null)
                {
                    selectedTrackId = defaultTrack.Id;
                }
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(request.SelectedLanguage))
            {
                var track = tracks.FirstOrDefault(t => t.Language == request.SelectedLanguage);
                if (track is not null)
                {
                    selectedTrackId = track.Id;
                }
            }
        }

        if (selectedTrackId is null)
        {
            return Ok(new PreserveResponse { Success = false, TrackSelected = null });
        }

        Plugin.Instance?.SetSelectedTrack(request.MediaId, selectedTrackId.Value);
        return Ok(new PreserveResponse { Success = true, TrackSelected = selectedTrackId });
    }

    private static SubtitlePreserverInfoResponse BuildInfo(object item)
    {
        var tracks = GetSubtitleTracks(item);
        if (tracks is null || tracks.Count == 0)
        {
            return new SubtitlePreserverInfoResponse
            {
                HasNativeSubtitles = false,
                CurrentSubtitleTrackId = null,
                NativeSubtitle = null
            };
        }

        var native = tracks.FirstOrDefault(t => !t.IsExternal);
        if (native is not null)
        {
            return new SubtitlePreserverInfoResponse
            {
                HasNativeSubtitles = true,
                CurrentSubtitleTrackId = native.Id,
                NativeSubtitle = native
            };
        }

        var defaultTrack = tracks.FirstOrDefault(t => t.DefaultTrack);
        if (defaultTrack is not null)
        {
            return new SubtitlePreserverInfoResponse
            {
                HasNativeSubtitles = false,
                CurrentSubtitleTrackId = defaultTrack.Id,
                NativeSubtitle = defaultTrack
            };
        }

        return new SubtitlePreserverInfoResponse
        {
            HasNativeSubtitles = false,
            CurrentSubtitleTrackId = null,
            NativeSubtitle = null
        };
    }

    /// <summary>
    /// Obtiene las pistas de subtítulos del item, mapeando los objetos
    /// SubtitleInfo del modelo de Jellyfin a nuestro SubtitleInfo.
    /// </summary>
    private static System.Collections.Generic.List<SubtitleInfo>? GetSubtitleTracks(object item)
    {
        var prop = item?.GetType().GetProperty("SubtitleTracks");
        if (prop is null || prop.GetValue(item) is not IEnumerable enumerable)
        {
            return null;
        }

        var list = new System.Collections.Generic.List<SubtitleInfo>();
        foreach (var obj in enumerable)
        {
            if (obj is null) continue;
            var idProp = obj.GetType().GetProperty("Id");
            var langProp = obj.GetType().GetProperty("Language");
            var isExternalProp = obj.GetType().GetProperty("IsExternal");
            var defaultTrackProp = obj.GetType().GetProperty("DefaultTrack");

            Guid id = idProp?.GetValue(obj) as Guid? ?? Guid.NewGuid();
            string? language = langProp?.GetValue(obj) as string;
            bool isExternal = isExternalProp?.GetValue(obj) as bool? ?? false;
            bool defaultTrack = defaultTrackProp?.GetValue(obj) as bool? ?? false;

            list.Add(new SubtitleInfo
            {
                Id = id,
                Language = language,
                IsExternal = isExternal,
                DefaultTrack = defaultTrack
            });
        }
        return list;
    }
}
