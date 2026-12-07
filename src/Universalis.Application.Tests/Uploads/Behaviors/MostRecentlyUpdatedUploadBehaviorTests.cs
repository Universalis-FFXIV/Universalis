using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MassTransit;
using Moq;
using Universalis.Application.Realtime.Messages;
using Universalis.Application.Tests.Mocks.DbAccess.Uploads;
using Universalis.Application.Tests.Mocks.GameData;
using Universalis.Application.Uploads.Behaviors;
using Universalis.Application.Uploads.Schema;
using Universalis.DbAccess.Queries.Uploads;
using Universalis.Entities.Uploads;
using Universalis.Tests;
using Xunit;

namespace Universalis.Application.Tests.Uploads.Behaviors;

public class MostRecentlyUpdatedUploadBehaviorTests
{
    private class TestResources
    {
        public MockGameDataProvider GameData { get; private init; }
        public MockMostRecentlyUpdatedDbAccess MostRecentlyUpdated { get; private init; }
        public List<ItemUpdate> Published { get; private init; }
        public MostRecentlyUpdatedUploadBehavior Behavior { get; private init; }

        public static TestResources Create(IPublishEndpoint bus = null)
        {
            var gameData = new MockGameDataProvider();
            var mostRecentlyUpdatedDb = new MockMostRecentlyUpdatedDbAccess();
            var published = new List<ItemUpdate>();
            var logger = new LogFixture<MostRecentlyUpdatedUploadBehavior>();
            var behavior = new MostRecentlyUpdatedUploadBehavior(gameData, mostRecentlyUpdatedDb,
                bus ?? CapturingPublisher(published).Object, logger);

            return new TestResources
            {
                GameData = gameData,
                MostRecentlyUpdated = mostRecentlyUpdatedDb,
                Published = published,
                Behavior = behavior,
            };
        }

        public Task<IList<WorldItemUpload>> GetStoredUploads(int worldId)
        {
            return MostRecentlyUpdated.GetAllMostRecent(new MostRecentlyUpdatedManyQuery
            {
                WorldIds = new[] { worldId },
                ValidItemIds = GameData.MarketableItemIds(),
            });
        }
    }

    private static Mock<IPublishEndpoint> CapturingPublisher(List<ItemUpdate> published)
    {
        var publisher = new Mock<IPublishEndpoint>();
        publisher
            .Setup(endpoint => endpoint.Publish(It.IsAny<ItemUpdate>(), It.IsAny<CancellationToken>()))
            .Callback<ItemUpdate, CancellationToken>((message, _) => published.Add(message))
            .Returns(Task.CompletedTask);
        return publisher;
    }

    private static Listing NewListing(int pricePerUnit, int quantity, object hq = null)
    {
        return new Listing { PricePerUnit = pricePerUnit, Quantity = quantity, Hq = hq ?? false };
    }

    private static Sale NewSale(long timestampUnixSeconds, int pricePerUnit = 100, int quantity = 1)
    {
        return new Sale { TimestampUnixSeconds = timestampUnixSeconds, PricePerUnit = pricePerUnit, Quantity = quantity };
    }

    [Fact]
    public void Behavior_DoesNotRun_WithoutWorldId()
    {
        var test = TestResources.Create();

        var upload = new UploadParameters
        {
            ItemId = 5333,
        };
        Assert.False(test.Behavior.ShouldExecute(upload));
    }

    [Fact]
    public void Behavior_DoesNotRun_InvalidWorldId()
    {
        var test = TestResources.Create();

        var upload = new UploadParameters
        {
            ItemId = 5333,
            WorldId = 0,
        };
        Assert.False(test.Behavior.ShouldExecute(upload));
    }

    [Fact]
    public void Behavior_DoesNotRun_WithoutItemId()
    {
        var test = TestResources.Create();

        var upload = new UploadParameters
        {
            WorldId = 74,
        };
        Assert.False(test.Behavior.ShouldExecute(upload));
    }

    [Fact]
    public async Task Behavior_Succeeds()
    {
        var test = TestResources.Create();

        var upload = new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
        };

        Assert.True(test.Behavior.ShouldExecute(upload));

        var result = await test.Behavior.Execute(null, upload);
        Assert.Null(result);

        var data = await test.GetStoredUploads(74);
        Assert.NotNull(data);
        Assert.Single(data);
        Assert.Equal(upload.ItemId.Value, data[0].ItemId);
        Assert.Equal(upload.WorldId.Value, data[0].WorldId);
    }

    [Fact]
    public async Task Behavior_PublishesItemUpdate_MatchingStoredUpload()
    {
        var test = TestResources.Create();

        var upload = new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
            Listings = new List<Listing> { NewListing(100, 1), NewListing(200, 2), NewListing(300, 3) },
            Sales = new List<Sale> { NewSale(1_700_000_000) },
        };

        await test.Behavior.Execute(null, upload);

        var message = Assert.Single(test.Published);
        Assert.Equal("item/update", message.Event);
        Assert.Equal(5333, message.ItemId);
        Assert.Equal(74, message.WorldId);
        Assert.Equal(3, message.ListingCount);
        Assert.Equal(6, message.UnitsForSale);
        Assert.Equal(100, message.MinPrice);
        Assert.Equal(1_700_000_000, message.LastSaleTimeUnixSeconds);

        // The event and the REST endpoint report the same upload time.
        var stored = await test.GetStoredUploads(74);
        Assert.Equal(Assert.Single(stored).LastUploadTimeUnixMilliseconds, message.LastUploadTimeUnixMilliseconds);
    }

    [Fact]
    public async Task Behavior_PublishesItemUpdate_ForUnchangedRepeatUpload()
    {
        // Listings and sales events only fire when data changes; ItemUpdate fires on every upload.
        var test = TestResources.Create();

        var upload = new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
            Listings = new List<Listing> { new() },
        };

        await test.Behavior.Execute(null, upload);
        await test.Behavior.Execute(null, upload);

        Assert.Equal(2, test.Published.Count);
    }

    [Fact]
    public async Task Behavior_PublishesZeroListingCount_ForEmptyMarket()
    {
        var test = TestResources.Create();

        await test.Behavior.Execute(null, new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
            Listings = new List<Listing>(),
            Sales = new List<Sale>(),
        });

        var message = Assert.Single(test.Published);
        Assert.Equal(0, message.ListingCount);
        Assert.Equal(0, message.UnitsForSale);
        Assert.Equal(0, message.MinPrice);
        Assert.Equal(0, message.MinPriceNq);
        Assert.Equal(0, message.MinPriceHq);
        Assert.Null(message.LastSaleTimeUnixSeconds);
    }

    [Fact]
    public async Task Behavior_PublishesNullListingCount_WhenUploadHasNoListings()
    {
        var test = TestResources.Create();

        await test.Behavior.Execute(null, new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
            Sales = new List<Sale> { NewSale(1_700_000_000) },
        });

        var message = Assert.Single(test.Published);
        Assert.Null(message.ListingCount);
        Assert.Null(message.UnitsForSale);
        Assert.Null(message.MinPrice);
        Assert.Null(message.MinPriceNq);
        Assert.Null(message.MinPriceHq);
        Assert.Equal(1_700_000_000, message.LastSaleTimeUnixSeconds);
    }

    [Fact]
    public async Task Behavior_OmitsSummary_WhenListingExceedsStackSize()
    {
        // The market board behavior skips this upload, so the listing is never stored.
        var test = TestResources.Create();

        await test.Behavior.Execute(null, new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
            Listings = new List<Listing> { NewListing(1, 9999) },
        });

        var message = Assert.Single(test.Published);
        Assert.Equal(5333, message.ItemId);
        Assert.Null(message.ListingCount);
        Assert.Null(message.MinPrice);
    }

    [Fact]
    public async Task Behavior_OmitsSummary_WhenUploaderListsOwnRetainer()
    {
        // The market board behavior rejects this upload, so the listing is never stored.
        var test = TestResources.Create();

        await test.Behavior.Execute(null, new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
            UploaderRetainerId = "retA",
            Listings = new List<Listing> { new() { PricePerUnit = 100, Quantity = 1, Hq = false, RetainerId = "retA" } },
        });

        var message = Assert.Single(test.Published);
        Assert.Equal(5333, message.ItemId);
        Assert.Null(message.ListingCount);
        Assert.Null(message.MinPrice);
    }

    [Fact]
    public async Task Behavior_KeepsLastSaleTime_WhenOnlyListingsAreRejected()
    {
        // The market board behavior stores the sales before it rejects the listings.
        var test = TestResources.Create();

        await test.Behavior.Execute(null, new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
            UploaderRetainerId = "retA",
            Listings = new List<Listing> { new() { PricePerUnit = 100, Quantity = 1, Hq = false, RetainerId = "retA" } },
            Sales = new List<Sale> { NewSale(1_700_000_000) },
        });

        var message = Assert.Single(test.Published);
        Assert.Null(message.ListingCount);
        Assert.Null(message.MinPrice);
        Assert.Equal(1_700_000_000, message.LastSaleTimeUnixSeconds);
    }

    [Fact]
    public async Task Behavior_OmitsSummary_WhenSalesAreRejected()
    {
        // The market board behavior stops at malformed sales, so nothing is stored.
        var test = TestResources.Create();

        await test.Behavior.Execute(null, new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
            Listings = new List<Listing> { NewListing(100, 1) },
            Sales = new List<Sale> { new() { TimestampUnixSeconds = 1_700_000_000, PricePerUnit = 100, Quantity = 1, BuyerName = "<b>" } },
        });

        var message = Assert.Single(test.Published);
        Assert.Null(message.ListingCount);
        Assert.Null(message.LastSaleTimeUnixSeconds);
    }

    [Fact]
    public void BuildItemUpdate_SummarizesListingsByQuality()
    {
        var listings = new List<Listing>
        {
            NewListing(120, 5),
            NewListing(90, 1),
            NewListing(150, 2, hq: true),
            NewListing(140, 1, hq: 1),
            // Not stored by the market board behavior, so not counted here either.
            NewListing(1, 0),
            new Listing { PricePerUnit = null, Quantity = 3 },
        };

        var message = MostRecentlyUpdatedUploadBehavior.BuildItemUpdate(5333, 74, 1_700_000_000_000, listings, null);

        Assert.Equal(4, message.ListingCount);
        Assert.Equal(9, message.UnitsForSale);
        Assert.Equal(90, message.MinPrice);
        Assert.Equal(90, message.MinPriceNq);
        Assert.Equal(140, message.MinPriceHq);
    }

    [Fact]
    public void BuildItemUpdate_SkipsNullEntries()
    {
        var listings = new List<Listing> { null, NewListing(100, 2) };
        var sales = new List<Sale> { null, NewSale(1_700_000_000) };

        var message = MostRecentlyUpdatedUploadBehavior.BuildItemUpdate(5333, 74, 1_700_000_000_000, listings, sales);

        Assert.Equal(1, message.ListingCount);
        Assert.Equal(2, message.UnitsForSale);
        Assert.Equal(100, message.MinPrice);
        Assert.Equal(1_700_000_000, message.LastSaleTimeUnixSeconds);
    }

    [Fact]
    public async Task Execute_DoesNothing_WhenCalledWithoutIds()
    {
        var test = TestResources.Create();

        // Skips ShouldExecute on purpose, as a careless caller might.
        var result = await test.Behavior.Execute(null, new UploadParameters { WorldId = 74 });

        Assert.Null(result);
        Assert.Empty(test.Published);
    }

    [Fact]
    public void BuildItemUpdate_DropsDuplicateListings_LikeStorage()
    {
        var listings = new List<Listing>
        {
            new() { ListingId = "a", PricePerUnit = 100, Quantity = 2, Hq = false },
            new() { ListingId = "a", PricePerUnit = 100, Quantity = 2, Hq = false },
            new() { ListingId = "b", PricePerUnit = 120, Quantity = 1, Hq = false },
        };

        var message = MostRecentlyUpdatedUploadBehavior.BuildItemUpdate(5333, 74, 1_700_000_000_000, listings, null);

        Assert.Equal(2, message.ListingCount);
        Assert.Equal(3, message.UnitsForSale);
    }

    [Fact]
    public void BuildItemUpdate_ReportsZero_ForMissingQuality()
    {
        var listings = new List<Listing> { NewListing(150, 2, hq: true) };

        var message = MostRecentlyUpdatedUploadBehavior.BuildItemUpdate(5333, 74, 1_700_000_000_000, listings, null);

        Assert.Equal(150, message.MinPrice);
        Assert.Equal(0, message.MinPriceNq);
        Assert.Equal(150, message.MinPriceHq);
    }

    [Fact]
    public void BuildItemUpdate_UsesNewestValidSale()
    {
        var sales = new List<Sale>
        {
            NewSale(1_700_000_100),
            NewSale(1_700_000_300),
            NewSale(1_700_000_200),
            // Invalid sales are not stored, so they cannot be the last sale.
            NewSale(1_800_000_000, pricePerUnit: 0),
            NewSale(1_800_000_000, quantity: 0),
        };

        var message = MostRecentlyUpdatedUploadBehavior.BuildItemUpdate(5333, 74, 1_700_000_000_000, null, sales);

        Assert.Equal(1_700_000_300, message.LastSaleTimeUnixSeconds);
    }

    [Fact]
    public void BuildItemUpdate_OmitsLastSaleTime_WhenNoValidSales()
    {
        var sales = new List<Sale> { NewSale(0) };

        var message = MostRecentlyUpdatedUploadBehavior.BuildItemUpdate(5333, 74, 1_700_000_000_000, null, sales);

        Assert.Null(message.LastSaleTimeUnixSeconds);
    }

    [Fact]
    public async Task Behavior_StillSucceeds_WhenPublishFails()
    {
        var publisher = new Mock<IPublishEndpoint>();
        publisher
            .Setup(endpoint => endpoint.Publish(It.IsAny<ItemUpdate>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker unavailable"));
        var test = TestResources.Create(publisher.Object);

        var result = await test.Behavior.Execute(null, new UploadParameters
        {
            ItemId = 5333,
            WorldId = 74,
        });

        Assert.Null(result);
        var stored = await test.GetStoredUploads(74);
        Assert.Single(stored);
    }
}