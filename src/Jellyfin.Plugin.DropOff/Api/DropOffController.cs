using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DropOff.Compat;
using Jellyfin.Plugin.DropOff.Core;
using Jellyfin.Plugin.DropOff.Services;
using Jellyfin.Plugin.DropOff.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.DropOff.Api;

/// <summary>HTTP API of the plugin, for administrators only: it shows and changes the data of every user.</summary>
[ApiController]
[Authorize(Policy = Policies.RequiresElevation)]
[Route("DropOff")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class DropOffController : ControllerBase
{
    private readonly DropOffService _service;
    private readonly HistoryStore _history;
    private readonly IJellyfinGateway _jellyfin;

    /// <summary>Initializes a new instance of the <see cref="DropOffController"/> class.</summary>
    /// <param name="service">The cleanup service.</param>
    /// <param name="history">The history.</param>
    /// <param name="jellyfin">The server.</param>
    public DropOffController(DropOffService service, HistoryStore history, IJellyfinGateway jellyfin)
    {
        _service = service;
        _history = history;
        _jellyfin = jellyfin;
    }

    /// <summary>Gets the last report, the history and the limits of the server.</summary>
    /// <response code="200">The state.</response>
    /// <returns>The state.</returns>
    [HttpGet("Status")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<StatusResponse> GetStatus()
        => new StatusResponse(_history.GetReport(), _history.GetEntries(), _jellyfin.GetLimits());

    /// <summary>Lists what would be cleaned with the saved settings. Nothing is changed.</summary>
    /// <param name="cancellationToken">Set when the client goes away.</param>
    /// <response code="200">The report.</response>
    /// <returns>The report.</returns>
    [HttpPost("Simulate")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<CleanupReport>> Simulate(CancellationToken cancellationToken)
        => await _service.RunAsync(simulate: true, null, cancellationToken).ConfigureAwait(false);

    /// <summary>Cleans with the saved settings.</summary>
    /// <response code="200">The report.</response>
    /// <returns>The report.</returns>
    [HttpPost("Run")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<CleanupReport>> Run()
        => await _service.RunAsync(simulate: false, null, CancellationToken.None).ConfigureAwait(false);

    /// <summary>Puts cleaned titles back as they were, except those played again since.</summary>
    /// <param name="request">The entries of the history.</param>
    /// <response code="200">How many titles are back.</response>
    /// <returns>How many titles are back.</returns>
    [HttpPost("Restore")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<RestoreResult>> Restore([FromBody, Required] RestoreRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await _service.RestoreAsync(request.Ids.ToHashSet(), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Clears the history. Hidden series stay hidden, and restored titles stay protected.</summary>
    /// <response code="204">Done.</response>
    /// <returns>Nothing.</returns>
    [HttpDelete("History")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public ActionResult ClearHistory()
    {
        _history.Clear();
        return NoContent();
    }
}

/// <summary>The state of the plugin.</summary>
/// <param name="Report">The last report.</param>
/// <param name="History">The history, most recent first.</param>
/// <param name="Limits">The limits Jellyfin applies while playing.</param>
public sealed record StatusResponse(CleanupReport? Report, IReadOnlyList<HistoryEntry> History, ServerLimits Limits);

/// <summary>What to restore.</summary>
public sealed record RestoreRequest
{
    /// <summary>Gets the entries of the history.</summary>
    [Required]
    public IReadOnlyList<Guid> Ids { get; init; } = [];
}
