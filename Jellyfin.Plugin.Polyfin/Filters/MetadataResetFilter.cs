using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Plugin.Polyfin.Database.Metadata;
using Jellyfin.Plugin.Polyfin.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Polyfin.Filters;

/// <summary>
/// Filter that clears manual translation edits when Jellyfin is asked to replace an item's metadata.
/// Runs on "Replace all metadata" and Identify, before Jellyfin handles the request.
/// </summary>
public class MetadataResetFilter(
    ILibraryManager libraryManager,
    MetadataStore metadataStore,
    ILogger<MetadataResetFilter> logger) : IAsyncActionFilter
{
    private readonly ILibraryManager _libraryManager = libraryManager;
    private readonly MetadataStore _metadataStore = metadataStore;
    private readonly ILogger<MetadataResetFilter> _logger = logger;

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if ((IsReplaceAll(context) || IsIdentify(context))
            && context.ActionArguments.TryGetValue("itemId", out var itemIdArgument)
            && itemIdArgument is Guid itemId)
        {
            HandleClearing(itemId);
        }

        await next().ConfigureAwait(false);
    }

    private static bool IsReplaceAll(ActionExecutingContext context)
    {
        return IsAction(context, "ItemRefresh", "RefreshItem")
            && context.ActionArguments.TryGetValue("replaceAllMetadata", out var replaceAllArgument)
            && replaceAllArgument is true;
    }

    private static bool IsIdentify(ActionExecutingContext context)
    {
        return IsAction(context, "ItemLookup", "ApplySearchCriteria");
    }

    private static bool IsAction(ActionExecutingContext context, string controllerName, string actionName)
    {
        return context.ActionDescriptor is ControllerActionDescriptor action
            && action.ControllerName == controllerName
            && action.ActionName == actionName;
    }

    private void HandleClearing(Guid itemId)
    {
        var supportedTypes = BackgroundMetadataRefresher.SupportedItemTypes;

        var item = _libraryManager.GetItemById(itemId);
        if (item is null)
        {
            return;
        }

        List<Guid> ids = [];
        if (item is Folder)
        {
            ids = _libraryManager.GetItemIds(new InternalItemsQuery
                {
                    AncestorIds = [itemId],
                    IncludeItemTypes = [.. supportedTypes],
                    IsLocked = false,
                }).ToList();
        }

        if (!item.IsLocked && supportedTypes.Contains(item.GetBaseItemKind()))
        {
            ids.Add(item.Id);
        }

        _metadataStore.BulkClearManual(ids);
        _logger.LogDebug("Replacing metadata for {Item}, cleared manual edits of {Count} items", item.Name, ids.Count);
    }
}
