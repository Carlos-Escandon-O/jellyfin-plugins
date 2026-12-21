using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Http;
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
    private readonly IMediaSourceManager _mediaSourceManager;

    public SubtitlePreserverController(
        ILibraryManager libraryManager,
        IMediaSourceManager mediaSourceManager,
        ILogger<SubtitlePreserverController> logger)
    {
        _libraryManager = libraryManager;
        _mediaSourceManager = mediaSourceManager;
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

        return Ok(BuildInfo(item));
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
        if (tracks.Count == 0)
        {
            _logger.LogWarning("[SubtitlePreserver] No hay pistas de subtítulos para {MediaId} ({MediaName})", request.MediaId, item.Name);
            return Ok(new PreserveResponse { Success = false, TrackSelected = null });
        }

        var hasNative = tracks.Any(t => !t.IsExternal);
        if (!hasNative)
        {
            _logger.LogWarning("[SubtitlePreserver] El item {MediaId} ({MediaName}) no tiene subtítulos nativos; solo externos", request.MediaId, item.Name);
        }

        SubtitleInfo? chosen = null;

        if (!string.IsNullOrWhiteSpace(request.SelectedLanguage))
        {
            // 1) Pista nativa en el idioma pedido (el caso ideal en iPhone).
            chosen = tracks.FirstOrDefault(t => !t.IsExternal && string.Equals(t.Language, request.SelectedLanguage, StringComparison.OrdinalIgnoreCase));

            // 2) Si no hay nativa en ese idioma y no se fuerza nativa, pista incrustada por defecto o cualquier nativa.
            if (chosen is null && request.ForceNative)
            {
                chosen = tracks.FirstOrDefault(t => !t.IsExternal && t.DefaultTrack)
                         ?? tracks.FirstOrDefault(t => !t.IsExternal);
            }

            // 3) Fallback: cualquier pista en el idioma pedido, prefiriendo DefaultTrack.
            chosen ??= tracks
                .Where(t => string.Equals(t.Language, request.SelectedLanguage, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t => !t.IsExternal)
                .ThenByDescending(t => t.DefaultTrack)
                .FirstOrDefault();
        }

        if (chosen is null && request.ForceNative)
        {
            chosen = tracks.FirstOrDefault(t => !t.IsExternal && t.DefaultTrack)
                     ?? tracks.FirstOrDefault(t => !t.IsExternal);
        }

        // Si no hay track nativo (o no se forzó), preferir DefaultTrack como pide la especificación.
        chosen ??= tracks.FirstOrDefault(t => t.DefaultTrack)
                   ?? tracks.OrderByDescending(t => !t.IsExternal).FirstOrDefault();

        if (chosen is null)
        {
            return Ok(new PreserveResponse { Success = false, TrackSelected = null });
        }

        if (chosen.IsExternal && hasNative)
        {
            _logger.LogWarning(
                "[SubtitlePreserver] La pista elegida para {MediaName} es externa; hay nativas disponibles pero ninguna coincide con el idioma {Lang}",
                item.Name,
                request.SelectedLanguage);
        }

        Plugin.Instance?.SetSelectedTrack(request.MediaId, chosen.Id);

        _logger.LogInformation(
            "[SubtitlePreserver] {MediaName}: pista seleccionada {TrackId} (lang={Lang}, external={External}, default={Default})",
            item.Name,
            chosen.Id,
            chosen.Language,
            chosen.IsExternal,
            chosen.DefaultTrack);

        return Ok(new PreserveResponse { Success = true, TrackSelected = chosen.Id });
    }

    private SubtitlePreserverInfoResponse BuildInfo(BaseItem item)
    {
        var tracks = GetSubtitleTracks(item);
        if (tracks.Count == 0)
        {
            return new SubtitlePreserverInfoResponse
            {
                HasNativeSubtitles = false,
                CurrentSubtitleTrackId = null,
                NativeSubtitle = null
            };
        }

        var native = tracks.FirstOrDefault(t => !t.IsExternal);
        if (native is null)
        {
            _logger.LogWarning("[SubtitlePreserver] El item {MediaId} ({MediaName}) no tiene subtítulos nativos", item.Id, item.Name);
        }

        Guid? currentTrackId = null;
        if (Plugin.Instance is not null && Plugin.Instance.TryGetSelectedTrack(item.Id, out var stored))
        {
            currentTrackId = tracks.Any(t => t.Id == stored) ? stored : null;
        }

        var preferred = native ?? tracks.FirstOrDefault(t => t.DefaultTrack) ?? tracks.FirstOrDefault();
        currentTrackId ??= preferred?.Id;

        return new SubtitlePreserverInfoResponse
        {
            HasNativeSubtitles = native is not null,
            CurrentSubtitleTrackId = currentTrackId,
            NativeSubtitle = native ?? tracks.FirstOrDefault(t => t.DefaultTrack) ?? preferred
        };
    }

    /// <summary>
    /// Obtiene las pistas de subtítulos reales del item a partir de sus MediaStreams.
    /// En Jellyfin 10.11 las pistas viven en MediaStream (Type == Subtitle), no en una
    /// propiedad SubtitleTracks del BaseItem.
    /// </summary>
    private List<SubtitleInfo> GetSubtitleTracks(BaseItem item)
    {
        List<SubtitleInfo> result = new();

        try
        {
            IEnumerable<MediaStream> streams = _mediaSourceManager.GetMediaStreams(item.Id);
            if (streams is null)
            {
                return result;
            }

            foreach (var stream in streams.Where(s => s.Type == MediaStreamType.Subtitle))
            {
                result.Add(new SubtitleInfo
                {
                    Id = DeterministicTrackId(item.Id, stream.Index),
                    Language = stream.Language,
                    IsExternal = stream.IsExternal,
                    DefaultTrack = stream.IsDefault,
                    StreamIndex = stream.Index
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[SubtitlePreserver] Error leyendo pistas de subtítulos de {MediaId}", item.Id);
        }

        return result;
    }

    /// <summary>Guid determinista por item + índice de stream, estable entre reinicios.</summary>
    private static Guid DeterministicTrackId(Guid mediaId, int streamIndex)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes($"{mediaId:N}:{streamIndex}"));
        return new Guid(bytes);
    }
}
