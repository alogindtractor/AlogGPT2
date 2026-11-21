using System.Text;
using System.Text.RegularExpressions;

namespace EphyraChatClient;

/// <summary>
/// Helpers for the bits of BBCode that are specific to Ephyra
/// </summary>
public static partial class EphyraBbCode
{
    /// <summary>
    /// Build a mention which will actually ping the user. What the web client produces when you pick someone from the
    /// @ autocomplete
    /// </summary>
    /// <param name="principalUuid">Principal UUID of whoever you're mentioning</param>
    /// <param name="displayName">Name to show. Purely decoration, the UUID is what counts</param>
    public static string Mention(string principalUuid, string displayName)
    {
        // Brackets would open or close tags and line breaks aren't allowed in the body of the tag
        var name = WhitespaceRegex().Replace(displayName.Replace("[", "").Replace("]", ""), " ").Trim();
        return $"[user={principalUuid}]{name}[/user]";
    }

    /// <summary>
    /// Turn [user=uuid]Name[/user] back into @Name, which is what you'd have received from Sneedchat
    /// </summary>
    public static string MentionsToPlainText(string bbcode)
    {
        return bbcode.Contains("[user=", StringComparison.OrdinalIgnoreCase)
            ? MentionRegex().Replace(bbcode, match => $"@{match.Groups["name"].Value}")
            : bbcode;
    }

    /// <summary>
    /// Principal UUIDs of everyone mentioned in the BBCode along with the name they were mentioned by
    /// </summary>
    public static List<(string PrincipalUuid, string Name)> ExtractMentions(string bbcode)
    {
        return MentionRegex().Matches(bbcode)
            .Select(match => (match.Groups["uuid"].Value.ToLowerInvariant(), match.Groups["name"].Value)).ToList();
    }

    /// <summary>
    /// Take out everything that's quoted, [quote] tags included, leaving only what the author wrote themselves.
    /// Replying to a message in the web client puts the whole of it in a [quote] at the top of yours
    /// </summary>
    /// <returns>
    /// The BBCode without its quotes, trimmed if anything was taken out. Empty if the message was nothing but a quote
    /// </returns>
    public static string StripQuotes(string bbcode)
    {
        if (!bbcode.Contains("[/quote]", StringComparison.OrdinalIgnoreCase)) return bbcode;
        var open = new Stack<int>();
        var quotes = new List<(int Start, int End)>();
        foreach (Match tag in QuoteTagRegex().Matches(bbcode))
        {
            if (tag.Value[1] != '/')
            {
                open.Push(tag.Index);
                continue;
            }

            // A closing tag with nothing to close is just text
            if (open.Count == 0) continue;
            quotes.Add((open.Pop(), tag.Index + tag.Length));
        }

        // A [quote] that's never closed is left where it is, there's nothing to say where it was meant to end
        if (quotes.Count == 0) return bbcode;
        var builder = new StringBuilder(bbcode.Length);
        var position = 0;
        foreach (var (start, end) in quotes.OrderBy(quote => quote.Start))
        {
            // A quote within a quote went along with the one it's in
            if (end <= position) continue;
            builder.Append(bbcode, position, start - position);
            position = end;
        }

        builder.Append(bbcode, position, bbcode.Length - position);
        return builder.ToString().Trim();
    }

    // [quote], [quote=Name] and [quote="Name, chat_message: uuid"], or the closing tag
    [GeneratedRegex(@"\[quote(?:=(?:""[^""]*""|[^\]]*))?\]|\[/quote\]", RegexOptions.IgnoreCase)]
    private static partial Regex QuoteTagRegex();

    [GeneratedRegex(@"\[user=(?<uuid>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\](?<name>[^\[\]\n]*)\[/user\]", RegexOptions.IgnoreCase)]
    private static partial Regex MentionRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
