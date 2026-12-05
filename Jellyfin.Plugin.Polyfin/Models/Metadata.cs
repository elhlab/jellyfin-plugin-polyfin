using System;
using Jellyfin.Plugin.Polyfin.Database.Metadata;

namespace Jellyfin.Plugin.Polyfin.Models;

/// <summary>
/// Translated metadata for an item.
/// </summary>
/// <param name="ItemId">The library item's id.</param>
/// <param name="Name">The title, if any.</param>
/// <param name="Overview">The overview, if any.</param>
/// <param name="Tagline">The tagline, if any.</param>
public sealed record Metadata(Guid ItemId, string? Name, string? Overview, string? Tagline)
{
    /// <summary>
    /// Gets a value indicating whether no field is filled.
    /// </summary>
    public bool IsEmpty => Name is null && Overview is null && Tagline is null;

    /// <summary>
    /// Creates metadata from stored metadata, preferring any fields set in the overrides.
    /// </summary>
    /// <param name="stored">The stored metadata.</param>
    /// <param name="overrides">Fields that replace the stored ones, or <see langword="null"/> if there are none.</param>
    /// <returns>The metadata.</returns>
    public static Metadata FromStored(StoredMetadata stored, Metadata? overrides) => new Metadata(
        stored.Guid,
        overrides?.Name ?? stored.Name,
        overrides?.Overview ?? stored.Overview,
        overrides?.Tagline ?? stored.Tagline);

    /// <summary>
    /// Creates metadata from fetched metadata.
    /// </summary>
    /// <param name="itemId">The library item's id.</param>
    /// <param name="fetched">The fetched metadata.</param>
    /// <returns>The metadata.</returns>
    public static Metadata FromFetched(Guid itemId, FetchedMetadata fetched) => new(itemId, fetched.Name, fetched.Overview, fetched.Tagline);

    /// <summary>
    /// Converts to stored metadata.
    /// </summary>
    /// <param name="locale">The locale of the metadata.</param>
    /// <param name="refreshedAt">When the metadata was refreshed.</param>
    /// <param name="addedAt">When the item was added to the library.</param>
    /// <returns>The stored metadata.</returns>
    public StoredMetadata ToStored(Locale locale, DateTimeOffset refreshedAt, DateTimeOffset addedAt) =>
        new StoredMetadata(ItemId, locale, Name, Overview, Tagline, refreshedAt, addedAt);
}
