using Jellyfin.Plugin.Polyfin.Database.Metadata;
using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.Polyfin.Tests.Database.Metadata;

public sealed class MetadataStoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private readonly MetadataStore _store;

    public MetadataStoreTests()
    {
        _store = new MetadataStore(_folder.FullName);
    }

    [Fact]
    public void Get_ReturnsReplacedMetadata()
    {
        var metadata = Samples.FullStored;

        _store.Replace(metadata);

        Assert.Equal(metadata, _store.Get(metadata.Guid, Samples.German));
        Assert.Null(_store.Get(metadata.Guid, Samples.German with { Country = null }));
    }

    [Fact]
    public void Replace_OverwritesAllButAddedAt()
    {
        var updated = new StoredMetadata(
            Samples.ItemId,
            Samples.German,
            "Neuer Titel",
            "Neue Beschreibung",
            null,
            Samples.RefreshedAt.AddMinutes(5),
            Samples.RefreshedAt.AddMinutes(5)
        );

        _store.Replace(Samples.FullStored);
        _store.Replace(updated);

        Assert.Equal(updated with { AddedAt = Samples.AddedAt }, _store.Get(updated.Guid, Samples.German));
    }

    [Fact]
    public void Replace_KeepsAddedAt()
    {
        _store.Replace(Samples.FullStored);
        _store.Replace(Samples.FullStored with { AddedAt = Samples.AddedAt.AddDays(5) });

        Assert.Equal(Samples.FullStored.AddedAt, _store.Get(Samples.ItemId, Samples.German)?.AddedAt);
    }

    [Fact]
    public void Fill_UpdatesWithoutClearing()
    {
        var refreshedAt = Samples.RefreshedAt.AddMinutes(5);

        _store.Replace(Samples.FullStored);
        _store.Fill(Samples.EmptyStored with { Name = "Neuer Titel", RefreshedAt = refreshedAt });

        Assert.Equal(
            Samples.FullStored with { Name = "Neuer Titel", RefreshedAt = refreshedAt },
            _store.Get(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void Fill_KeepsAddedAt()
    {
        _store.Replace(Samples.FullStored);
        _store.Fill(Samples.FullStored with { AddedAt = Samples.AddedAt.AddDays(5) });

        Assert.Equal(Samples.FullStored.AddedAt, _store.Get(Samples.ItemId, Samples.German)?.AddedAt);
    }

    [Fact]
    public void Fill_UpdatesAllButAddedAt()
    {
        var updated = new StoredMetadata(
            Samples.ItemId,
            Samples.German,
            "Neuer Titel",
            "Neue Beschreibung",
            "Neuer Slogan",
            Samples.RefreshedAt.AddMinutes(5),
            Samples.RefreshedAt.AddMinutes(5)
        );

        _store.Replace(Samples.FullStored);
        _store.Fill(updated);

        Assert.Equal(updated with { AddedAt = Samples.AddedAt }, _store.Get(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void Fill_InsertsMissingRow()
    {
        var metadata = Samples.FullStored;

        _store.Fill(metadata);

        Assert.Equal(metadata, _store.Get(metadata.Guid, Samples.German));
    }

    [Fact]
    public void Enumerate_ReturnsRequestedLocale()
    {
        var first = Samples.FullStored;
        var second = Samples.EmptyStored with { Guid = Guid.NewGuid() };

        _store.Replace(first);
        _store.Replace(second);
        _store.Replace(Samples.FullStored with { Guid = Guid.NewGuid(), Locale = Samples.French });

        Assert.Equivalent(new[] { first, second }, _store.Enumerate(Samples.German), strict: true);
    }

    [Fact]
    public void ManualValuesAreStored()
    {
        _store.FillManual(Samples.ManualMetadata, Samples.German, Samples.AddedAt);

        Assert.Equal(Samples.ManualMetadata, _store.GetManual(Samples.ItemId, Samples.German));
        Assert.Null(_store.GetManual(Samples.ItemId, Samples.French));
    }

    [Fact]
    public void ManualEditCreatesRowDueForRefresh()
    {
        _store.FillManual(Samples.ManualMetadata, Samples.German, Samples.AddedAt);

        Assert.Equal(
            Samples.EmptyStored with { RefreshedAt = DateTimeOffset.UnixEpoch },
            _store.Get(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void ManualEditKeepsProviderValues()
    {
        _store.Replace(Samples.FullStored);
        _store.FillManual(Samples.ManualMetadata, Samples.German, Samples.AddedAt.AddDays(5));

        Assert.Equal(Samples.FullStored, _store.Get(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void UneditedFieldKeepsEarlierManualValue()
    {
        _store.FillManual(Samples.EmptyMetadata with { Name = Samples.ManualMetadata.Name }, Samples.German, Samples.AddedAt);
        _store.FillManual(Samples.EmptyMetadata with { Overview = Samples.ManualMetadata.Overview }, Samples.German, Samples.AddedAt);

        Assert.Equal(
            Samples.EmptyMetadata with { Name = Samples.ManualMetadata.Name, Overview = Samples.ManualMetadata.Overview },
            _store.GetManual(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void EmptiedManualValueIsKept()
    {
        _store.FillManual(Samples.EmptyMetadata with { Tagline = string.Empty }, Samples.German, Samples.AddedAt);

        Assert.Equal(string.Empty, _store.GetManual(Samples.ItemId, Samples.German)?.Tagline);
    }

    [Fact]
    public void ReplaceKeepsManualValues()
    {
        _store.FillManual(Samples.ManualMetadata, Samples.German, Samples.AddedAt);
        _store.Replace(Samples.FullStored);

        Assert.Equal(Samples.ManualMetadata, _store.GetManual(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void FillKeepsManualValues()
    {
        _store.FillManual(Samples.ManualMetadata, Samples.German, Samples.AddedAt);
        _store.Fill(Samples.FullStored);

        Assert.Equal(Samples.ManualMetadata, _store.GetManual(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void BulkClearClearsGivenItemsOnly()
    {
        var otherId = Guid.NewGuid();
        _store.FillManual(Samples.ManualMetadata with { ItemId = otherId }, Samples.German, Samples.AddedAt);
        _store.FillManual(Samples.ManualMetadata, Samples.German, Samples.AddedAt);
        _store.FillManual(Samples.ManualMetadata, Samples.French, Samples.AddedAt);

        _store.BulkClearManual([Samples.ItemId]);

        Assert.Equal(Samples.EmptyMetadata, _store.GetManual(Samples.ItemId, Samples.German));
        Assert.Equal(Samples.EmptyMetadata, _store.GetManual(Samples.ItemId, Samples.French));

        Assert.Equal(
            Samples.ManualMetadata with { ItemId = otherId },
            _store.GetManual(otherId, Samples.German));
    }

    [Fact]
    public void BulkClearsOnlyManualFields()
    {
        _store.Replace(Samples.FullStored);
        _store.FillManual(Samples.ManualMetadata, Samples.German, Samples.AddedAt);

        _store.BulkClearManual([Samples.ItemId]);

        Assert.Equal(Samples.FullStored, _store.Get(Samples.ItemId, Samples.German));
        Assert.Equal(Samples.EmptyMetadata, _store.GetManual(Samples.ItemId, Samples.German));
    }

    public void Dispose()
    {
        // Pooling keeps the db file open; release it so the folder can be deleted.
        SqliteConnection.ClearAllPools();
        _folder.Delete(recursive: true);
    }
}
