using System;
using System.Collections.Generic;
using System.Linq;
using Universalis.Application.Common;
using Universalis.Application.Controllers;
using Universalis.GameData;
using Xunit;

namespace Universalis.Application.Tests.Common;

public class ChineseServersMergeTests
{
    private sealed class ChineseMergeTestGameDataProvider : IGameDataProvider
    {
        private readonly IReadOnlyDictionary<int, string> _worlds;
        private readonly IReadOnlyDictionary<string, int> _worldsReversed;
        private readonly IReadOnlySet<int> _worldIds;
        private readonly IReadOnlyList<DataCenter> _dataCenters;

        public ChineseMergeTestGameDataProvider()
        {
            var allWorlds = ChineseServers.Worlds()
                .Concat(TraditionalChineseServers.Worlds())
                .Concat(KoreanServers.Worlds())
                .Concat(new[]
                {
                    new World { Id = 74, Name = "Coeurl" },
                    new World { Id = 34, Name = "Brynhildr" },
                })
                .ToArray();

            _worlds = allWorlds.ToDictionary(w => w.Id, w => w.Name);
            _worldsReversed = allWorlds.ToDictionary(w => w.Name, w => w.Id);
            _worldIds = new SortedSet<int>(allWorlds.Select(w => w.Id));
            _dataCenters = ChineseServers.DataCenters()
                .Concat(TraditionalChineseServers.DataCenters())
                .Concat(KoreanServers.DataCenters())
                .Concat(new[]
                {
                    new DataCenter
                    {
                        Name = "Crystal",
                        Region = "North-America",
                        WorldIds = new[] { 74, 34 },
                    },
                })
                .ToArray();
        }

        public IReadOnlyDictionary<int, string> AvailableWorlds() => _worlds;

        public IReadOnlyDictionary<string, int> AvailableWorldsReversed() => _worldsReversed;

        public IReadOnlySet<int> AvailableWorldIds() => _worldIds;

        public IReadOnlySet<int> MarketableItemIds() => new SortedSet<int>();

        public IReadOnlyDictionary<int, int> MarketableItemStackSizes() => new Dictionary<int, int>();

        public IEnumerable<DataCenter> DataCenters() => _dataCenters;
    }

    private sealed class TestWorldDcRegionController : WorldDcRegionControllerBase
    {
        public TestWorldDcRegionController(IGameDataProvider gameData) : base(gameData)
        {
        }

        public bool ResolveWorldIds(string worldOrDc, out int[] worldIds)
        {
            worldIds = Array.Empty<int>();
            return TryGetWorldDc(worldOrDc, out var worldDcRegion)
                && TryGetWorldIds(worldDcRegion, out worldIds);
        }
    }

    [Fact]
    public void ChineseServers_DataCenters_HasSingleUnifiedLuXingNiaoDcWithAll28Worlds()
    {
        var dataCenters = ChineseServers.DataCenters().ToArray();
        var worlds = ChineseServers.Worlds().ToArray();

        Assert.Single(dataCenters);
        var dc = dataCenters[0];
        Assert.Equal("陆行鸟", dc.Name);
        Assert.Equal("中国", dc.Region);

        Assert.Equal(28, worlds.Length);
        Assert.Equal(28, dc.WorldIds.Length);
        Assert.Equal(28, dc.WorldIds.Distinct().Count());
        Assert.Equal(
            worlds.Select(w => w.Id).OrderBy(id => id),
            dc.WorldIds.OrderBy(id => id));
    }

    [Theory]
    [InlineData("莫古力", "陆行鸟")]
    [InlineData("猫小胖", "陆行鸟")]
    [InlineData("豆豆柴", "陆行鸟")]
    [InlineData("陆行鸟", "陆行鸟")]
    [InlineData("陸行鳥", "陸行鳥")]
    [InlineData("Crystal", "Crystal")]
    [InlineData("", "")]
    [InlineData(null, null)]
    public void ChineseServers_NormalizeDataCenter_MapsLegacyDcsAndLeavesOthersUnchanged(string input, string expected)
    {
        Assert.Equal(expected, ChineseServers.NormalizeDataCenter(input));
    }

    [Theory]
    [InlineData("陆行鸟")]
    [InlineData("LuXingNiao")]
    [InlineData("luxingniao")]
    [InlineData("莫古力")]
    [InlineData("MoGuLi")]
    [InlineData("moguli")]
    [InlineData("猫小胖")]
    [InlineData("MaoXiaoPang")]
    [InlineData("豆豆柴")]
    [InlineData("DouDouChai")]
    public void WorldDcRegion_TryParse_ResolvesCurrentAndLegacyCnDcsToLuXingNiao(string input)
    {
        var gameData = new ChineseMergeTestGameDataProvider();

        var parsed = WorldDcRegion.TryParse(input, gameData, out var result);

        Assert.True(parsed);
        Assert.NotNull(result);
        Assert.False(result.IsWorld);
        Assert.True(result.IsDc);
        Assert.False(result.IsRegion);
        Assert.Equal("陆行鸟", result.DcName);
        Assert.Equal("中国", result.RegionName);
    }

    [Theory]
    [InlineData("中国")]
    [InlineData("China")]
    public void WorldDcRegion_TryParse_ResolvesCnRegion(string input)
    {
        var gameData = new ChineseMergeTestGameDataProvider();

        var parsed = WorldDcRegion.TryParse(input, gameData, out var result);

        Assert.True(parsed);
        Assert.NotNull(result);
        Assert.False(result.IsWorld);
        Assert.False(result.IsDc);
        Assert.True(result.IsRegion);
        Assert.Null(result.DcName);
        Assert.Equal("中国", result.RegionName);
    }

    [Theory]
    [InlineData("陸行鳥")]
    [InlineData("TcLuXingNiao")]
    public void WorldDcRegion_TryParse_PreservesTraditionalChineseLuXingNiao(string input)
    {
        var gameData = new ChineseMergeTestGameDataProvider();

        var parsed = WorldDcRegion.TryParse(input, gameData, out var result);

        Assert.True(parsed);
        Assert.NotNull(result);
        Assert.False(result.IsWorld);
        Assert.True(result.IsDc);
        Assert.False(result.IsRegion);
        Assert.Equal("陸行鳥", result.DcName);
        Assert.Equal("繁中服", result.RegionName);
    }

    [Theory]
    [InlineData("红玉海", 1167)]
    [InlineData("HongYuHai", 1167)]
    public void WorldDcRegion_TryParse_PreservesSingleCnWorldResolution(string input, int expectedWorldId)
    {
        var gameData = new ChineseMergeTestGameDataProvider();

        var parsed = WorldDcRegion.TryParse(input, gameData, out var result);

        Assert.True(parsed);
        Assert.NotNull(result);
        Assert.True(result.IsWorld);
        Assert.False(result.IsDc);
        Assert.Null(result.DcName);
        Assert.Equal(expectedWorldId, result.WorldId);
        Assert.Equal("红玉海", result.WorldName);
    }

    [Theory]
    [InlineData("陆行鸟")]
    [InlineData("莫古力")]
    [InlineData("猫小胖")]
    [InlineData("豆豆柴")]
    [InlineData("中国")]
    [InlineData("China")]
    public void WorldDcRegionControllerBase_TryGetWorldIds_ReturnsAll28UniqueCnWorldIds(string input)
    {
        var gameData = new ChineseMergeTestGameDataProvider();
        var controller = new TestWorldDcRegionController(gameData);
        var expectedIds = ChineseServers.Worlds().Select(w => w.Id).OrderBy(id => id).ToArray();

        var ok = controller.ResolveWorldIds(input, out var worldIds);

        Assert.True(ok);
        Assert.Equal(28, worldIds.Length);
        Assert.Equal(28, worldIds.Distinct().Count());
        Assert.Equal(expectedIds, worldIds.OrderBy(id => id));
    }

    [Fact]
    public void WorldToDcRegion_MapsAll28CnWorldsToLuXingNiaoChina()
    {
        var gameData = new ChineseMergeTestGameDataProvider();
        var mapper = new WorldToDcRegion(gameData);

        foreach (var world in ChineseServers.Worlds())
        {
            var (dc, region) = mapper.Get(world.Id);
            Assert.Equal("陆行鸟", dc);
            Assert.Equal("中国", region);
        }

        foreach (var tcWorld in TraditionalChineseServers.Worlds())
        {
            var (dc, region) = mapper.Get(tcWorld.Id);
            Assert.Equal("陸行鳥", dc);
            Assert.Equal("繁中服", region);
        }
    }

    [Theory]
    [InlineData("陆行鸟")]
    [InlineData("莫古力")]
    [InlineData("猫小胖")]
    [InlineData("豆豆柴")]
    public void Servers_TryResolveWorlds_ResolvesCurrentAndLegacyCnDcsToAll28Worlds(string input)
    {
        var gameData = new ChineseMergeTestGameDataProvider();
        var expectedIds = ChineseServers.Worlds().Select(w => w.Id).OrderBy(id => id).ToArray();

        Assert.True(Servers.TryParse(input, out var servers));
        Assert.True(servers.TryResolveWorlds(gameData, out var worlds));

        var resolved = worlds.ToArray();
        Assert.Equal(28, resolved.Length);
        Assert.Equal(28, resolved.Select(w => w.Id).Distinct().Count());
        Assert.Equal(expectedIds, resolved.Select(w => w.Id).OrderBy(id => id));
    }

    [Theory]
    [InlineData("莫古力,猫小胖", 28)]
    [InlineData("陆行鸟,莫古力,猫小胖,豆豆柴", 28)]
    [InlineData("1167,莫古力", 28)]
    [InlineData("红玉海,陆行鸟", 28)]
    [InlineData("莫古力,Crystal", 30)]
    public void Servers_TryResolveWorlds_DeduplicatesCombinedAndLegacyCnQueries(string input, int expectedCount)
    {
        var gameData = new ChineseMergeTestGameDataProvider();

        Assert.True(Servers.TryParse(input, out var servers));
        Assert.True(servers.TryResolveWorlds(gameData, out var worlds));

        var resolved = worlds.ToArray();
        Assert.Equal(expectedCount, resolved.Length);
        Assert.Equal(expectedCount, resolved.Select(w => w.Id).Distinct().Count());
    }
}
