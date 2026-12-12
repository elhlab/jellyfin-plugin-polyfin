using Jellyfin.Plugin.Polyfin.Database.Metadata;
using Jellyfin.Plugin.Polyfin.Filters;
using Jellyfin.Plugin.Polyfin.Models;
using Jellyfin.Plugin.Polyfin.Services;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Dto;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Polyfin.Tests.Filters;

public sealed class EditorSaveFilterTests : IDisposable
{
    private static readonly Language German = new Language("de", "Deutsch", Samples.German);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private readonly MetadataStore _store;
    private readonly EditorSaveFilter _filter;

    public EditorSaveFilterTests()
    {
        _store = new MetadataStore(_folder.FullName);

        // HandleSave only uses the resolver and the store, and Find never accesses the fetcher.
        var resolver = new MetadataResolver(_store, null!, TimeProvider.System, NullLogger<MetadataResolver>.Instance);
        _filter = new EditorSaveFilter(null!, null!, resolver, _store, null!, NullLogger<EditorSaveFilter>.Instance);
    }

    [Fact]
    public void LibraryValuesAreNotStored()
    {
        _store.Replace(Samples.EmptyStored with { Name = Samples.Name });
        var movie = new Movie
        {
            Id = Samples.ItemId,
            Name = "Original title",
            Overview = "Original overview",
            Tagline = "Original tagline",
        };

        // The user edits the Name but other fields are from the library.
        var editedItem = new BaseItemDto
        {
            Id = Samples.ItemId,
            Name = Samples.ManualMetadata.Name,
            Overview = movie.Overview,
            Taglines = [movie.Tagline],
        };

        _filter.HandleSave(movie, editedItem, German);

        var expected = Samples.EmptyMetadata with { Name = Samples.ManualMetadata.Name };
        Assert.Equal(expected, _store.GetManual(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void ClearedFieldsAreStoredAsEmpty()
    {
        _store.Replace(Samples.EmptyStored with { Name = Samples.Name });
        var movie = new Movie
        {
            Id = Samples.ItemId,
            Name = "Original title",
            Overview = "Original overview",
            Tagline = "Original tagline",
        };

        // The user cleared the overview and tagline. The editor sends an empty list for a cleared tagline.
        var editedItem = new BaseItemDto
        {
            Id = Samples.ItemId,
            Name = Samples.Name,
            Overview = "",
            Taglines = [],
        };

        _filter.HandleSave(movie, editedItem, German);

        var expected = Samples.EmptyMetadata with { Overview = "", Tagline = "" };
        Assert.Equal(expected, _store.GetManual(Samples.ItemId, Samples.German));
    }

    [Theory]
    [InlineData("Original overview\n")]
    [InlineData("\nOriginal overview")]
    [InlineData("  Original overview  ")]
    public void SurroundingWhiteSpaceIsNotAChange(string editedOverview)
    {
        _store.Replace(Samples.EmptyStored with { Name = Samples.Name });
        var movie = new Movie
        {
            Id = Samples.ItemId,
            Name = "Original title",
            Overview = "Original overview",
            Tagline = "Original tagline",
        };

        // The overview only gained whitespace at the start or end.
        var editedItem = new BaseItemDto
        {
            Id = Samples.ItemId,
            Name = Samples.Name,
            Overview = editedOverview,
            Taglines = [movie.Tagline],
        };

        _filter.HandleSave(movie, editedItem, German);

        var manual = _store.GetManual(Samples.ItemId, Samples.German);

        Assert.Null(manual?.Overview);
        Assert.Equal(Samples.EmptyMetadata, manual);
    }

    [Fact]
    public void EmptyFieldsAreOnlyStoredWhenCleared()
    {
        var movie = new Movie
        {
            Id = Samples.ItemId,
            Name = "Original title",
            Overview = null,
            Tagline = null,
        };

        // The user only edits the name. The editor sends missing library values as blanks.
        var editedItem = new BaseItemDto
        {
            Id = Samples.ItemId,
            Name = Samples.ManualMetadata.Name,
            Overview = "",
            Taglines = [],
        };

        _filter.HandleSave(movie, editedItem, German);

        var expected = Samples.EmptyMetadata with { Name = Samples.ManualMetadata.Name };
        Assert.Equal(expected, _store.GetManual(Samples.ItemId, Samples.German));
    }

    [Fact]
    public void MovieFieldsAreRestored()
    {
        var movie = new Movie
        {
            Id = Samples.ItemId,
            Name = "Original title",
            Overview = "Original overview",
            Tagline = "Original tagline",
        };

        var editedItem = new BaseItemDto
        {
            Id = Samples.ItemId,
            Name = Samples.Name,
            Overview = Samples.Overview,
            Taglines = [Samples.Tagline],
        };

        EditorSaveFilter.RestoreLibraryValues(movie, editedItem);

        Assert.Equal("Original title", editedItem.Name);
        Assert.Equal("Original overview", editedItem.Overview);
        Assert.Equal(["Original tagline"], editedItem.Taglines);
    }

    [Fact]
    public void UntranslatedEditsAreKept()
    {
        var movie = new Movie { ProductionYear = 1999 };
        var editedItem = new BaseItemDto { ProductionYear = 2001 };

        EditorSaveFilter.RestoreLibraryValues(movie, editedItem);

        Assert.Equal(2001, editedItem.ProductionYear);
    }

    public void Dispose()
    {
        // Pooling keeps the db file open; release it so the folder can be deleted.
        SqliteConnection.ClearAllPools();
        _folder.Delete(recursive: true);
    }
}
