using System;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.Polyfin.Database.Metadata;
using Jellyfin.Plugin.Polyfin.Models;
using Jellyfin.Plugin.Polyfin.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Dto;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Polyfin.Filters;

/// <summary>
/// Filter that saves metadata editor changes to translated fields as the user's translation, instead of in the library.
/// Other fields, and edits from users without a language, are saved to the library as usual.
/// </summary>
/// <param name="authorizationContext">Instance of the <see cref="IAuthorizationContext"/> interface. Used to identify the user.</param>
/// <param name="languageResolver">Instance of the <see cref="LanguageResolver"/> used to check if the user is shown translated metadata.</param>
/// <param name="metadataResolver">Instance of the <see cref="MetadataResolver"/> used to find the translated values the user was shown.</param>
/// <param name="metadataStore">Instance of the <see cref="MetadataStore"/> used to save the user's edits.</param>
/// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface. Used to read the item's library values.</param>
/// <param name="logger">Instance of the <see cref="ILogger"/>.</param>
public class EditorSaveFilter(
    IAuthorizationContext authorizationContext,
    LanguageResolver languageResolver,
    MetadataResolver metadataResolver,
    MetadataStore metadataStore,
    ILibraryManager libraryManager,
    ILogger<EditorSaveFilter> logger) : IAsyncActionFilter
{
    private readonly IAuthorizationContext _authorizationContext = authorizationContext;
    private readonly LanguageResolver _languageResolver = languageResolver;
    private readonly MetadataResolver _metadataResolver = metadataResolver;
    private readonly MetadataStore _metadataStore = metadataStore;
    private readonly ILibraryManager _libraryManager = libraryManager;
    private readonly ILogger<EditorSaveFilter> _logger = logger;

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (IsItemUpdate(context)
            && context.ActionArguments.TryGetValue("itemId", out var itemIdArgument)
            && itemIdArgument is Guid itemId
            && context.ActionArguments.TryGetValue("request", out var editedItemArgument)
            && editedItemArgument is BaseItemDto editedItem)
        {
            await InterceptSaveAsync(context, itemId, editedItem).ConfigureAwait(false);
        }

        await next().ConfigureAwait(false);
    }

    private static bool IsItemUpdate(ActionExecutingContext context)
    {
        return context.ActionDescriptor is ControllerActionDescriptor action
            && action.ControllerName == "ItemUpdate"
            && action.ActionName == "UpdateItem";
    }

    /// <summary>
    /// Stores a movie's changed translated fields for the user's language and restores the library values in the request.
    /// </summary>
    private async Task InterceptSaveAsync(ActionExecutingContext context, Guid itemId, BaseItemDto editedItem)
    {
        var httpContext = context.HttpContext;
        var authInfo = await _authorizationContext.GetAuthorizationInfo(httpContext).ConfigureAwait(false);
        var language = _languageResolver.Resolve(authInfo.UserId, httpContext.Request.Headers.AcceptLanguage.ToString());

        // If the user had no language they were editing the real library values which should go directly to the library.
        if (language is null)
        {
            return;
        }

        var item = _libraryManager.GetItemById(itemId);
        if (item is null || item.GetBaseItemKind() != BaseItemKind.Movie)
        {
            return;
        }

        HandleSave(item, editedItem, language);
        RestoreLibraryValues(item, editedItem);
    }

    /// <summary>
    /// Restores the movie's current library values in the translated fields of the edited item.
    /// </summary>
    /// <param name="movie">The movie as it is in the library.</param>
    /// <param name="editedItem">The item as the metadata editor sent it. Changed in place.</param>
    internal static void RestoreLibraryValues(BaseItem movie, BaseItemDto editedItem)
    {
        editedItem.Name = movie.Name;
        editedItem.Overview = movie.Overview;
        editedItem.Taglines = movie.Tagline is null
            ? []
            : [movie.Tagline];
    }

    /// <summary>
    /// Gets the translated fields the user changed in the metadata editor.
    /// </summary>
    /// <param name="item">The item as it is in the library.</param>
    /// <param name="editedItem">The item as the metadata editor sent it.</param>
    /// <param name="language">The language the user is shown metadata in.</param>
    /// <returns>The changed fields, with <see langword="null"/> for fields that did not change.</returns>
    internal Metadata GetChangedMetadata(BaseItem item, BaseItemDto editedItem, Language language)
    {
        var metadata = _metadataResolver.Find(item.Id, language.MetadataLocale) ?? new Metadata(item.Id, null, null, null);

        var changes = new Metadata(
            item.Id,
            GetChangedValue(editedItem.Name, metadata.Name ?? item.Name),
            GetChangedValue(editedItem.Overview, metadata.Overview ?? item.Overview),
            GetChangedValue(
                editedItem.Taglines?.FirstOrDefault(),
                metadata.Tagline ?? item.Tagline));

        return changes;
    }

    /// <summary>
    /// Returns the edited value if it differs from the served value, ignoring line ending and surrounding whitespace differences.
    /// </summary>
    /// <param name="edited">The value the metadata editor sent.</param>
    /// <param name="served">The value the user was shown.</param>
    /// <returns>The edited value with whitespace trimmed, or <see langword="null"/> if it did not change.</returns>
    private static string? GetChangedValue(string? edited, string? served)
    {
        var normalizedEdited = Normalize(edited);
        return normalizedEdited != Normalize(served) ? normalizedEdited : null;

        static string Normalize(string? value) => (value ?? string.Empty).ReplaceLineEndings("\n").Trim();
    }

    /// <summary>
    /// Handles saving modified translated fields to our metadata library.
    /// </summary>
    /// <param name="item">The item as it is in the library.</param>
    /// <param name="editedItem">The item as the metadata editor sent it.</param>
    /// <param name="language">The language the user is shown metadata in.</param>
    internal void HandleSave(BaseItem item, BaseItemDto editedItem, Language language)
    {
        var changed = GetChangedMetadata(item, editedItem, language);
        if (changed.IsEmpty)
        {
            _logger.LogDebug("No translated fields changed in editor save of {Item}", item.Name);
            return;
        }

        var addedAt = new DateTimeOffset(DateTime.SpecifyKind(item.DateCreated, DateTimeKind.Utc));
        _metadataStore.FillManual(changed, language.MetadataLocale, addedAt);

        _logger.LogInformation("Stored editor changes of {Item} as {Language} translation", item.Name, language.Name);
    }
}
