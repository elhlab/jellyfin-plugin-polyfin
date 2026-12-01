using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using Jellyfin.Plugin.Polyfin.Models;
using Microsoft.Data.Sqlite;

namespace Jellyfin.Plugin.Polyfin.Database.Metadata;

/// <summary>
/// Stores metadata in an sqlite database.
/// </summary>
public class MetadataStore
{
    // Interpolated straight into SQL. Only column names should go in here.
    private static readonly string[] Columns =
    [
        "guid", "locale",
        "name", "overview", "tagline",
        "refreshed_at", "added_at",
    ];

    private static readonly string ColumnList = string.Join(", ", Columns.Select(column => $"\"{column}\""));

    private static readonly string ParameterList = string.Join(", ", Columns.Select(column => $"${column}"));

    // A row created by a manual edit has never been refreshed. A time this old makes it due right away.
    private static readonly DateTimeOffset NeverRefreshed = DateTimeOffset.UnixEpoch;

    private readonly string _connectionString;

    /// <summary>
    /// Initializes a new instance of the <see cref="MetadataStore"/> class, migrating the
    /// database to the latest schema if needed.
    /// </summary>
    /// <param name="dataFolderPath">The folder the sqlite database lives in. Must already exist.</param>
    public MetadataStore(string dataFolderPath)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Join(dataFolderPath, "metadata.db"),
            Pooling = true,
        }.ConnectionString;

        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        MigrationRunner.Migrate(connection, EmbeddedMigrations.For<MetadataStore>());
    }

    /// <summary>
    /// Looks up the stored metadata for an item in a given locale.
    /// </summary>
    /// <param name="itemId">The library item's id.</param>
    /// <param name="locale">The locale to match.</param>
    /// <returns>The stored metadata, or <see langword="null"/> if nothing is stored for this item and locale.</returns>
    public StoredMetadata? Get(Guid itemId, Locale locale)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();

        // Interpolated lists are derived from Columns, never user input.
#pragma warning disable CA2100
        command.CommandText =
            $"""
            SELECT {ColumnList}
            FROM metadata
            WHERE "guid" = $guid AND "locale" = $locale;
            """;
#pragma warning restore CA2100
        command.Parameters.AddWithValue("$guid", itemId.ToString());
        command.Parameters.AddWithValue("$locale", locale.ToTag());

        using var reader = command.ExecuteReader();
        return reader.Read() ? FromReader(reader) : null;
    }

    /// <summary>
    /// Reads every row stored in a given locale.
    /// </summary>
    /// <param name="locale">The locale to match.</param>
    /// <returns>The stored metadata of each row.</returns>
    public IEnumerable<StoredMetadata> Enumerate(Locale locale)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();

        // Interpolated lists are derived from Columns, never user input.
#pragma warning disable CA2100
        command.CommandText =
            $"""
            SELECT {ColumnList}
            FROM metadata
            WHERE "locale" = $locale;
            """;
#pragma warning restore CA2100
        command.Parameters.AddWithValue("$locale", locale.ToTag());

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            yield return FromReader(reader);
        }
    }

    /// <summary>
    /// Stores metadata for an item and locale,
    /// overwriting any field on an existing row except the <c>added_at</c> field.
    /// </summary>
    /// <param name="metadata">The metadata to store.</param>
    /// <remarks>
    /// <c>AddedAt</c> is not updated. It is set once when the row is added.
    /// </remarks>
    public void Replace(StoredMetadata metadata)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();

        // Interpolated lists are derived from Columns, never user input.
#pragma warning disable CA2100
        command.CommandText =
            $"""
            INSERT INTO metadata ({ColumnList})
            VALUES ({ParameterList})
            ON CONFLICT ("guid", "locale") DO UPDATE SET
                "name" = excluded."name",
                "overview" = excluded."overview",
                "tagline" = excluded."tagline",
                "refreshed_at" = excluded."refreshed_at"
            """;
#pragma warning restore CA2100
        WriteParameters(command, metadata);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Stores metadata for an item and locale, keeping the stored value of any field that is
    /// <see langword="null"/> in <paramref name="metadata"/>.
    /// </summary>
    /// <param name="metadata">The metadata to store.</param>
    /// <remarks>
    /// <c>AddedAt</c> is not updated. It is set once when the row is added.
    /// </remarks>
    public void Fill(StoredMetadata metadata)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();

        // Interpolated lists are derived from Columns, never user input.
#pragma warning disable CA2100
        command.CommandText =
            $"""
            INSERT INTO metadata ({ColumnList})
            VALUES ({ParameterList})
            ON CONFLICT ("guid", "locale") DO UPDATE SET
                "name" = COALESCE(excluded."name", "name"),
                "overview" = COALESCE(excluded."overview", "overview"),
                "tagline" = COALESCE(excluded."tagline", "tagline"),
                "refreshed_at" = excluded."refreshed_at"
            """;
#pragma warning restore CA2100
        WriteParameters(command, metadata);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Looks up the manually edited values for an item in a given locale.
    /// </summary>
    /// <param name="itemId">The library item's id.</param>
    /// <param name="locale">The locale to match.</param>
    /// <returns>
    /// The manual values, with <see langword="null"/> for fields that were never edited,
    /// or <see langword="null"/> if nothing is stored for this item and locale.
    /// </returns>
    public Models.Metadata? GetManual(Guid itemId, Locale locale)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT "manual_name", "manual_overview", "manual_tagline"
            FROM metadata
            WHERE "guid" = $guid AND "locale" = $locale;
            """;
        command.Parameters.AddWithValue("$guid", itemId.ToString());
        command.Parameters.AddWithValue("$locale", locale.ToTag());

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new Models.Metadata(
            itemId,
            GetNullableString(reader, "manual_name"),
            GetNullableString(reader, "manual_overview"),
            GetNullableString(reader, "manual_tagline"));
    }

    /// <summary>
    /// Stores manually edited values for an item and locale, keeping the stored manual value of any field
    /// that is <see langword="null"/> in <paramref name="manual"/>.
    /// </summary>
    /// <param name="manual">The edited values. An empty string means the field was emptied on purpose.</param>
    /// <param name="locale">The locale the values are in.</param>
    /// <param name="addedAt">When the item was added to the library. Only used if the row is new.</param>
    /// <remarks>
    /// Provider values, <c>refreshed_at</c> and <c>added_at</c> of an existing row are not changed.
    /// A new row has no provider values and is due for a refresh right away.
    /// </remarks>
    public void FillManual(Models.Metadata manual, Locale locale, DateTimeOffset addedAt)
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO metadata ("guid", "locale", "manual_name", "manual_overview", "manual_tagline", "refreshed_at", "added_at")
            VALUES ($guid, $locale, $manual_name, $manual_overview, $manual_tagline, $refreshed_at, $added_at)
            ON CONFLICT ("guid", "locale") DO UPDATE SET
                "manual_name" = COALESCE(excluded."manual_name", "manual_name"),
                "manual_overview" = COALESCE(excluded."manual_overview", "manual_overview"),
                "manual_tagline" = COALESCE(excluded."manual_tagline", "manual_tagline")
            """;
        command.Parameters.AddWithValue("$guid", manual.ItemId.ToString());
        command.Parameters.AddWithValue("$locale", locale.ToTag());
        AddNullableParameter(command, "$manual_name", manual.Name);
        AddNullableParameter(command, "$manual_overview", manual.Overview);
        AddNullableParameter(command, "$manual_tagline", manual.Tagline);
        command.Parameters.AddWithValue("$refreshed_at", NeverRefreshed);
        command.Parameters.AddWithValue("$added_at", addedAt);
        command.ExecuteNonQuery();
    }

    private static StoredMetadata FromReader(SqliteDataReader reader) => new StoredMetadata(
        Guid.Parse(reader.GetString("guid")),
        Locale.FromTag(reader.GetString("locale"))!,
        GetNullableString(reader, "name"),
        GetNullableString(reader, "overview"),
        GetNullableString(reader, "tagline"),
        reader.GetFieldValue<DateTimeOffset>("refreshed_at"),
        reader.GetFieldValue<DateTimeOffset>("added_at"));

    private static void WriteParameters(SqliteCommand command, StoredMetadata metadata)
    {
        command.Parameters.AddWithValue("$guid", metadata.Guid.ToString());
        command.Parameters.AddWithValue("$locale", metadata.Locale.ToTag());
        AddNullableParameter(command, "$name", metadata.Name);
        AddNullableParameter(command, "$overview", metadata.Overview);
        AddNullableParameter(command, "$tagline", metadata.Tagline);
        command.Parameters.AddWithValue("$refreshed_at", metadata.RefreshedAt);
        command.Parameters.AddWithValue("$added_at", metadata.AddedAt);
    }

    private static string? GetNullableString(SqliteDataReader reader, string column)
        => reader.IsDBNull(column) ? null : reader.GetString(column);

    private static void AddNullableParameter(SqliteCommand command, string name, object? value)
        => command.Parameters.AddWithValue(name, value ?? DBNull.Value);
}
