using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PointlessWaymarks.CmsData.Database;
using PointlessWaymarks.CmsData.Database.Models;

namespace PointlessWaymarks.CmsData.BracketCodes;

public static class BracketCodeSnippet
{
    public const string BracketCodeToken = "snippet";

    public static string Create(Snippet content)
    {
        return $"{{{{{BracketCodeToken} {content.ContentId}; {content.Title}}}}}";
    }

    public static async Task<List<Snippet>> DbContentFromBracketCodes(string? toProcess,
        IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(toProcess)) return [];

        progress?.Report("Searching for Snippet Codes...");

        var guidList = BracketCodeCommon.ContentBracketCodeMatches(toProcess, BracketCodeToken)
            .Select(x => x.contentGuid).Distinct().ToList();

        var returnList = new List<Snippet>();

        if (!guidList.Any()) return returnList;

        var context = await Db.Context().ConfigureAwait(false);

        foreach (var loopMatch in guidList)
        {
            var dbContent = context.Snippets.FirstOrDefault(x => x.ContentId == loopMatch);
            if (dbContent == null) continue;

            progress?.Report($"Snippet Code - Adding Db Snippet For {dbContent.Title}");

            returnList.Add(dbContent);
        }

        return returnList;
    }

    /// <summary>
    ///     Replaces Snippet Bracket Codes with the Snippet Body Content - Snippet Bracket Codes embedded in the
    ///     Snippet Body Content are also processed until no embedded Snippet Codes remain. A Snippet Code that
    ///     would create a cycle (a Snippet that directly or indirectly contains itself) is left unprocessed.
    /// </summary>
    public static async Task<string?> Process(string? toProcess, IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(toProcess)) return string.Empty;

        progress?.Report("Searching for Snippet Codes...");

        if (!BracketCodeCommon.ContentBracketCodeMatches(toProcess, BracketCodeToken).Any()) return toProcess;

        var context = await Db.Context().ConfigureAwait(false);

        return await ProcessWithAncestors(toProcess, [], context, new Dictionary<Guid, Snippet?>(), progress)
            .ConfigureAwait(false);
    }

    private static async Task<string> ProcessWithAncestors(string toProcess, HashSet<Guid> ancestorSnippetIds,
        PointlessWaymarksContext context, Dictionary<Guid, Snippet?> snippetCache, IProgress<string>? progress)
    {
        if (string.IsNullOrWhiteSpace(toProcess)) return toProcess;

        var resultList = BracketCodeCommon.ContentBracketCodeMatches(toProcess, BracketCodeToken);

        if (!resultList.Any()) return toProcess;

        var replacements = new Dictionary<string, string>();

        foreach (var loopMatch in resultList)
        {
            if (replacements.ContainsKey(loopMatch.bracketCodeText)) continue;

            if (ancestorSnippetIds.Contains(loopMatch.contentGuid))
            {
                progress?.Report(
                    $"Snippet Code - Skipping Snippet {loopMatch.contentGuid} - Snippet Code would create a cycle");
                continue;
            }

            if (!snippetCache.TryGetValue(loopMatch.contentGuid, out var dbContent))
            {
                dbContent = await context.Snippets.FirstOrDefaultAsync(x => x.ContentId == loopMatch.contentGuid)
                    .ConfigureAwait(false);
                snippetCache[loopMatch.contentGuid] = dbContent;
            }

            if (dbContent == null) continue;

            progress?.Report("Adding Snippet from Code");

            var childAncestors = new HashSet<Guid>(ancestorSnippetIds) { loopMatch.contentGuid };

            replacements[loopMatch.bracketCodeText] = await ProcessWithAncestors(dbContent.BodyContent ?? string.Empty,
                childAncestors, context, snippetCache, progress).ConfigureAwait(false);
        }

        if (!replacements.Any()) return toProcess;

        //Replace in a single pass so that text inserted from an expanded Snippet (including any
        //unprocessed cycle codes) is not affected by later replacements at this level.
        var pattern = string.Join("|",
            replacements.Keys.OrderByDescending(x => x.Length).Select(Regex.Escape));

        return Regex.Replace(toProcess, pattern, m => replacements[m.Value]);
    }

    private static async Task<string?> ProcessSingleLevel(string? toProcess, IProgress<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(toProcess)) return string.Empty;

        var resultList = BracketCodeCommon.ContentBracketCodeMatches(toProcess, BracketCodeToken);

        if (!resultList.Any()) return toProcess;

        var context = await Db.Context().ConfigureAwait(false);

        foreach (var loopMatch in resultList)
        {
            var dbContent =
                await context.Snippets.FirstOrDefaultAsync(x => x.ContentId == loopMatch.contentGuid).ConfigureAwait(false);
            if (dbContent == null) continue;

            progress?.Report("Adding Snippet from Code");

            toProcess = toProcess.Replace(loopMatch.bracketCodeText, dbContent.BodyContent);
        }

        return toProcess;
    }

    public static async Task<(Guid snippetContentId, List<Guid> relatedSnippetContentId)> SnippetContentIdRelatedSnippetContentIds(Guid contentId, IProgress<string>? progress = null)
    {
        var context = await Db.Context().ConfigureAwait(false);

        var initialSnippet = await context.Snippets.SingleOrDefaultAsync(x => x.ContentId == contentId).ConfigureAwait(false);

        var returnInformation = (contentId, new List<Guid>());

        if (initialSnippet == null) return returnInformation;

        var currentBody = initialSnippet.BodyContent;

        var embeddedContentIds = BracketCodeCommon.ContentBracketCodeMatches(currentBody, BracketCodeToken)
            .Select(x => x.contentGuid).Distinct().ToList();

        var cycleDetected = false;

        while (embeddedContentIds.Any() && !cycleDetected)
        {
            if (embeddedContentIds.Any(x => returnInformation.Item2.Contains(x)) || embeddedContentIds.Any(x => x.Equals(returnInformation.contentId)))
            {
                cycleDetected = true;
                continue;
            }

            returnInformation.Item2.AddRange(embeddedContentIds);

            currentBody = await ProcessSingleLevel(currentBody, progress);

            embeddedContentIds = BracketCodeCommon.ContentBracketCodeMatches(currentBody, BracketCodeToken)
                .Select(x => x.contentGuid).Distinct().ToList();
        }

        return returnInformation;
    }
}