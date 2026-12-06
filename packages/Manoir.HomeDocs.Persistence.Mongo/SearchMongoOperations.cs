using System.Globalization;
using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Logic;
using Manoir.HomeDocs.Operations;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

/// <summary>Writes the search entries: one per published page, derived from it.</summary>
internal static class MongoSearchIndex
{
    private static readonly Dictionary<string, string> CategoryLabels = new(StringComparer.Ordinal)
    {
        ["page"] = "page",
        ["piece"] = "pièce",
        ["emplacement"] = "emplacement rangement",
        ["procedure"] = "procédure",
        ["equipement"] = "équipement appareil",
        ["depannage"] = "dépannage problème",
        ["technique"] = "documentation technique"
    };

    public static async Task WriteAsync(HomeDocsMongoStore store, ContentPage page, CancellationToken cancellationToken)
    {
        if (!page.IsPublished)
        {
            await RemoveAsync(store, page.Id, cancellationToken);
            return;
        }
        await store.SearchEntries.ReplaceOneAsync(entry => entry.PageId == page.Id, ToEntry(page),
            new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }

    public static Task RemoveAsync(HomeDocsMongoStore store, Guid pageId, CancellationToken cancellationToken) =>
        store.SearchEntries.DeleteOneAsync(entry => entry.PageId == pageId, cancellationToken);

    /// <summary>Rebuilds every entry from the stored pages.</summary>
    public static async Task RebuildAsync(HomeDocsMongoStore store, CancellationToken cancellationToken)
    {
        var pages = await store.Pages.Find(page => page.IsPublished).ToListAsync(cancellationToken);
        await store.SearchEntries.DeleteManyAsync(FilterDefinition<SearchEntryDocument>.Empty, cancellationToken);
        if (pages.Count > 0)
            await store.SearchEntries.InsertManyAsync(pages.Select(page => ToEntry(page.ToContract())), cancellationToken: cancellationToken);
    }

    private static SearchEntryDocument ToEntry(ContentPage page) => new()
    {
        PageId = page.Id,
        Title = page.Title,
        Slug = page.Slug,
        CategoryId = page.Category,
        CategoryLabel = CategoryLabels.GetValueOrDefault(page.Category, page.Category),
        Summary = SearchText.BuildSummary(page.Markdown),
        Body = SearchText.ToPlainText(page.Markdown),
        Contexts = [.. page.Contexts],
        Locked = page.RequiresAuthentication
    };
}

/// <summary>
/// Full-text search over the search entries, computed in memory: a home manual holds at most a few hundred
/// pages. Ranking is Okapi BM25 with the column weights of the former index (title 10, summary 4, body 1,
/// category 2), matching is by whole word, phrase or word prefix on normalized text (lower case, no accents).
/// </summary>
internal sealed class SearchMongoOperations(HomeDocsMongoStore store) : ISearchOperations
{
    private const int TitleColumn = 0;
    private const int SummaryColumn = 1;
    private const int BodyColumn = 2;
    private const int CategoryColumn = 3;
    private static readonly double[] Weights = [10.0, 4.0, 1.0, 2.0];
    private const double K1 = 1.2;
    private const double B = 0.75;
    private const int ExcerptTokens = 16;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(
        SearchQuery query,
        string contextId,
        bool includeProtectedBody,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var groups = query.Groups
            .Select(group => group
                .Select(term => new Phrase(SearchText.Tokenize(term.Text).ToArray(), term.Prefix))
                .Where(phrase => phrase.Tokens.Length > 0)
                .DistinctBy(phrase => string.Join(' ', phrase.Tokens) + (phrase.Prefix ? "*" : string.Empty))
                .ToArray())
            .Where(group => group.Length > 0)
            .ToArray();
        if (groups.Length == 0 || limit <= 0) return [];

        var all = (await store.SearchEntries.Find(FilterDefinition<SearchEntryDocument>.Empty).ToListAsync(cancellationToken))
            .Select(IndexedEntry.From).ToList();
        if (all.Count == 0) return [];
        var phrases = groups.SelectMany(group => group).ToArray();
        var averageLength = all.Average(entry => entry.Length);
        var documentCounts = phrases.Select(phrase => all.Count(entry => entry.Matches(phrase, AllColumns))).ToArray();

        var hits = new List<(SearchHit Hit, double Score)>();
        foreach (var entry in all.Where(entry => entry.IsVisibleIn(contextId)))
        {
            // The body of a protected page is never matched without access: it stays findable by its head only.
            var columns = entry.Document.Locked && !includeProtectedBody ? HeadColumns : AllColumns;
            if (!groups.All(group => group.Any(phrase => entry.Matches(phrase, columns)))) continue;

            var score = 0.0;
            for (var index = 0; index < phrases.Length; index++)
            {
                var frequency = columns.Sum(column => Weights[column] * entry.Count(phrases[index], column));
                if (frequency == 0) continue;
                var idf = Math.Max(1e-6, Math.Log((all.Count - documentCounts[index] + 0.5) / (documentCounts[index] + 0.5)));
                score += idf * frequency * (K1 + 1) / (frequency + K1 * (1 - B + B * entry.Length / averageLength));
            }

            var excerpt = columns == AllColumns ? entry.Excerpt(phrases) : null;
            var document = entry.Document;
            hits.Add((new SearchHit(document.PageId, document.Title, document.Slug, document.CategoryId, document.Summary,
                string.IsNullOrWhiteSpace(excerpt) ? null : excerpt, document.Locked), score));
        }

        return hits
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => hit.Hit.Title, StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true))
            .Take(limit)
            .Select(hit => hit.Hit)
            .ToList();
    }

    public async Task<IReadOnlyList<SearchVocabularyTerm>> GetVocabularyAsync(CancellationToken cancellationToken = default)
    {
        var entries = await store.SearchEntries.Find(FilterDefinition<SearchEntryDocument>.Empty).ToListAsync(cancellationToken);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var terms = new HashSet<string>(StringComparer.Ordinal);
            foreach (var text in new[] { entry.Title, entry.Summary, entry.Body, entry.CategoryLabel })
                terms.UnionWith(SearchText.Tokenize(text));
            foreach (var term in terms) counts[term] = counts.GetValueOrDefault(term) + 1;
        }
        return counts.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new SearchVocabularyTerm(pair.Key, pair.Value)).ToList();
    }

    public async Task<IReadOnlyList<SearchVisiblePage>> ListVisiblePagesAsync(string contextId, CancellationToken cancellationToken = default)
    {
        var filter = Builders<SearchEntryDocument>.Filter.Size(entry => entry.Contexts, 0) |
            Builders<SearchEntryDocument>.Filter.AnyEq(entry => entry.Contexts, contextId);
        return (await store.SearchEntries.Find(filter).ToListAsync(cancellationToken))
            .Select(entry => new SearchVisiblePage(entry.PageId, entry.Title)).ToList();
    }

    private static readonly int[] AllColumns = [TitleColumn, SummaryColumn, BodyColumn, CategoryColumn];
    private static readonly int[] HeadColumns = [TitleColumn, SummaryColumn, CategoryColumn];

    private sealed record Phrase(string[] Tokens, bool Prefix);

    private readonly record struct Token(string Text, int Start, int End);

    private sealed class IndexedEntry
    {
        private Token[][] columns = null!;

        public SearchEntryDocument Document { get; private init; } = null!;
        public string Body { get; private init; } = null!;
        public int Length { get; private set; }

        public static IndexedEntry From(SearchEntryDocument document)
        {
            var entry = new IndexedEntry { Document = document, Body = document.Body };
            entry.columns =
            [
                Tokenize(document.Title), Tokenize(document.Summary), Tokenize(document.Body), Tokenize(document.CategoryLabel)
            ];
            entry.Length = entry.columns.Sum(column => column.Length);
            return entry;
        }

        public bool IsVisibleIn(string contextId) =>
            Document.Contexts.Count == 0 || Document.Contexts.Contains(contextId, StringComparer.Ordinal);

        public bool Matches(Phrase phrase, int[] allowed) => allowed.Any(column => Positions(phrase, column).Any());

        public int Count(Phrase phrase, int column) => Positions(phrase, column).Count();

        private IEnumerable<int> Positions(Phrase phrase, int column)
        {
            var tokens = columns[column];
            for (var start = 0; start + phrase.Tokens.Length <= tokens.Length; start++)
                if (MatchesAt(tokens, start, phrase)) yield return start;
        }

        private static bool MatchesAt(Token[] tokens, int start, Phrase phrase)
        {
            for (var index = 0; index < phrase.Tokens.Length; index++)
            {
                var token = tokens[start + index].Text;
                var wanted = phrase.Tokens[index];
                var last = index == phrase.Tokens.Length - 1;
                if (last && phrase.Prefix ? !token.StartsWith(wanted, StringComparison.Ordinal) : token != wanted)
                    return false;
            }
            return true;
        }

        /// <summary>The window of the body that holds the most matched phrases, as in a classic snippet.</summary>
        public string? Excerpt(IReadOnlyList<Phrase> phrases)
        {
            var tokens = columns[BodyColumn];
            if (tokens.Length == 0) return null;
            var hits = phrases
                .SelectMany((phrase, index) => Positions(phrase, BodyColumn).Select(position => (Position: position, Phrase: index, phrase.Tokens.Length)))
                .ToList();
            var bestStart = 0;
            var bestScore = -1;
            var candidates = hits.Count == 0 ? [0] : hits.Select(hit => Math.Max(0, Math.Min(hit.Position, tokens.Length - ExcerptTokens))).Distinct();
            foreach (var start in candidates)
            {
                var end = start + ExcerptTokens;
                var covered = hits.Where(hit => hit.Position >= start && hit.Position + hit.Length <= end).ToList();
                var score = covered.Select(hit => hit.Phrase).Distinct().Count() * 1000 + covered.Count;
                if (score > bestScore) (bestScore, bestStart) = (score, start);
            }
            var last = Math.Min(tokens.Length, bestStart + ExcerptTokens) - 1;
            var text = Body[tokens[bestStart].Start..tokens[last].End];
            if (bestStart > 0) text = "…" + text;
            if (last < tokens.Length - 1) text += "…";
            return text;
        }

        /// <summary>Words of the text with their place in it, so that an excerpt keeps the original spelling.</summary>
        private static Token[] Tokenize(string text)
        {
            var tokens = new List<Token>();
            var index = 0;
            while (index < text.Length)
            {
                if (!IsWordCharacter(text[index]))
                {
                    index++;
                    continue;
                }
                var start = index;
                while (index < text.Length && IsWordCharacter(text[index])) index++;
                var normalized = SearchText.Normalize(text[start..index]);
                if (normalized.Length > 0) tokens.Add(new Token(normalized, start, index));
            }
            return [.. tokens];
        }

        private static bool IsWordCharacter(char character) =>
            char.IsLetterOrDigit(character) || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark;
    }
}
