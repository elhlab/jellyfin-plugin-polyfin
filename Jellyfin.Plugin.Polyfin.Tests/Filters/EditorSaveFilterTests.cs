using Jellyfin.Plugin.Polyfin.Filters;
using Jellyfin.Plugin.Polyfin.Models;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Dto;

namespace Jellyfin.Plugin.Polyfin.Tests.Filters;

public class EditorSaveFilterTests
{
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

        var libraryValues = new Metadata(movie.Id, movie.Name, movie.Overview, movie.Tagline);
        Assert.Equal(libraryValues, Samples.FromDto(editedItem));
    }

    [Fact]
    public void UntranslatedEditsAreKept()
    {
        var movie = new Movie { ProductionYear = 1999 };
        var editedItem = new BaseItemDto { ProductionYear = 2001 };

        EditorSaveFilter.RestoreLibraryValues(movie, editedItem);

        Assert.Equal(2001, editedItem.ProductionYear);
    }
}
