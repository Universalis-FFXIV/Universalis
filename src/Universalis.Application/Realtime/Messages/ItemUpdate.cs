using System.Collections.Generic;
using MongoDB.Bson.Serialization.Attributes;

namespace Universalis.Application.Realtime.Messages;

public class ItemUpdate : SocketMessage
{
    [BsonElement("item")]
    public int ItemId { get; init; }

    [BsonElement("world")]
    public int WorldId { get; init; }

    [BsonElement("lastUploadTime")]
    public long LastUploadTimeUnixMilliseconds { get; init; }

    [BsonElement("listingsCount")]
    [BsonIgnoreIfNull]
    public int? ListingsCount { get; init; }

    [BsonElement("unitsForSale")]
    [BsonIgnoreIfNull]
    public int? UnitsForSale { get; init; }

    [BsonElement("minPrice")]
    [BsonIgnoreIfNull]
    public int? MinPrice { get; init; }

    [BsonElement("minPriceNQ")]
    [BsonIgnoreIfNull]
    public int? MinPriceNq { get; init; }

    [BsonElement("minPriceHQ")]
    [BsonIgnoreIfNull]
    public int? MinPriceHq { get; init; }

    [BsonElement("lastSaleTime")]
    [BsonIgnoreIfNull]
    public long? LastSaleTimeUnixSeconds { get; init; }

    [BsonIgnore]
    private Dictionary<string, string>? _filterValues;

    public ItemUpdate() : base("item", "update")
    {
    }

    public override IReadOnlyDictionary<string, string> GetFilterValues()
    {
        return _filterValues ??= new Dictionary<string, string>
        {
            ["item"] = ItemId.ToString(),
            ["world"] = WorldId.ToString(),
        };
    }
}