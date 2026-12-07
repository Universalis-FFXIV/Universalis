using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MassTransit;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Universalis.Application.Realtime.Messages;
using Universalis.Application.Uploads.Schema;
using Universalis.DbAccess.Uploads;
using Universalis.Entities.AccessControl;
using Universalis.Entities.Uploads;
using Universalis.GameData;

namespace Universalis.Application.Uploads.Behaviors;

public class MostRecentlyUpdatedUploadBehavior : IUploadBehavior
{
    private readonly IGameDataProvider _gameData;
    private readonly IMostRecentlyUpdatedDbAccess _mostRecentlyUpdatedDb;
    private readonly IPublishEndpoint _bus;
    private readonly ILogger<MostRecentlyUpdatedUploadBehavior> _logger;

    public MostRecentlyUpdatedUploadBehavior(
        IGameDataProvider gameData,
        IMostRecentlyUpdatedDbAccess mostRecentlyUpdatedDb,
        IPublishEndpoint bus,
        ILogger<MostRecentlyUpdatedUploadBehavior> logger)
    {
        _gameData = gameData;
        _mostRecentlyUpdatedDb = mostRecentlyUpdatedDb;
        _bus = bus;
        _logger = logger;
    }

    public bool ShouldExecute(UploadParameters parameters)
    {
        return parameters.ItemId.HasValue
               && parameters.WorldId.HasValue
               && _gameData.AvailableWorldIds().Contains(parameters.WorldId.Value);
    }

    public async Task<IActionResult> Execute(ApiKey source, UploadParameters parameters, CancellationToken cancellationToken = default)
    {
        using var activity = Util.ActivitySource.StartActivity("MostRecentlyUpdatedUploadBehavior.Execute");

        if (parameters.WorldId is not { } worldId || parameters.ItemId is not { } itemId)
        {
            return null;
        }

        var uploadTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await _mostRecentlyUpdatedDb.Push(worldId, new WorldItemUpload
        {
            ItemId = itemId,
            WorldId = worldId,
            LastUploadTimeUnixMilliseconds = uploadTime,
        }, cancellationToken);

        // Only the parts the market board behavior will store are summarized,
        // so the event never reports data that was rejected.
        var (salesStored, listingsStored) = _gameData.MarketableItemStackSizes().TryGetValue(itemId, out var stackSize)
            ? MarketBoardUploadBehavior.WillStore(parameters, stackSize)
            : (false, false);
        var update = BuildItemUpdate(itemId, worldId, uploadTime,
            listingsStored ? parameters.Listings : null,
            salesStored ? parameters.Sales : null);

        // Published after the store write, so a client that reacts to this event by
        // calling the most-recently-updated endpoint sees the same upload there.
        await PublishItemUpdate(update, cancellationToken);

        return null;
    }

    internal static ItemUpdate BuildItemUpdate(int itemId, int worldId, long uploadTime,
IEnumerable<Listing> uploadedListings, IEnumerable<Sale> uploadedSales)
    {
        // Cleaned exactly as the market board behavior does before storing, so the summary
        // matches the stored listings (and the REST market endpoint).
        var listings = uploadedListings == null
            ? null
            : MarketBoardUploadBehavior.CleanUploadedListings(uploadedListings.OfType<Listing>(), itemId, worldId, null);
        var lastSale = uploadedSales?
            .Where(s => s is { TimestampUnixSeconds: > 0, PricePerUnit: > 0, Quantity: > 0 })
            .Max(s => s.TimestampUnixSeconds);

        return new ItemUpdate
        {
            ItemId = itemId,
            WorldId = worldId,
            LastUploadTimeUnixMilliseconds = uploadTime,
            ListingCount = listings?.Count,
            UnitsForSale = listings?.Sum(l => l.Quantity),
            MinPrice = MinPricePerUnit(listings),
            MinPriceNq = MinPricePerUnit(listings?.Where(l => !l.Hq)),
            MinPriceHq = MinPricePerUnit(listings?.Where(l => l.Hq)),
            LastSaleTimeUnixSeconds = lastSale,
        };
    }

    // Null when the upload carried no listings; 0 when none match, as on the REST endpoint.
    private static int? MinPricePerUnit(IEnumerable<Entities.MarketBoard.Listing> listings)
    {
        return listings == null ? null : listings.Min(l => (int?)l.PricePerUnit) ?? 0;
    }

    private async Task PublishItemUpdate(ItemUpdate message, CancellationToken cancellationToken)
    {
        if (_bus == null) return;

        try
        {
            await _bus.Publish(message, cancellationToken);
        }
        catch (Exception e)
        {
            _logger?.LogError(e, "Failed to publish ItemUpdate event");
        }
    }
}