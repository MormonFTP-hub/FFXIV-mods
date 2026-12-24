using System.Text.RegularExpressions;

namespace WipeTally;

/// <summary>What somebody wrote in party chat about a wipe.</summary>
public enum Owning
{
    /// <summary>Nothing about it.</summary>
    None,

    /// <summary>"sorry", "oops": likely about the wipe, but it does not say so.</summary>
    Sorry,

    /// <summary>"mb", "that was me": they say it was them.</summary>
    Clear,
}

/// <summary>
/// Reads "that was me" out of party chat. It is the only thing that settles a wipe without guessing: whoever says so knows best.
/// Made from what people wrote after 266 wipes; the text itself is never kept.
/// </summary>
public static class OwnUp
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex Clear = new(
        @"\b(mb|my\s?b|my\s?bad|my\s(fault|mistake)|me\sagain)\b|\b(that|it|this)\s?(was|is|were)\s(all\s)?(me|mine|on\sme)\b|\b(that'?s|it'?s|this\sis)\s(all\s)?on\sme\b|^\W*(was\s)?me\W*$" +
        @"|\bi\s(just\s|totally\s|completely\s)?(messed|fucked|fked|screwed|griefed|trolled|skipped|forgot|missed|died\sto|misread|panicked|fat\s?fingered)\b|\bblame\sme\b", Plain);

    private static readonly Regex Sorry = new(@"^\W*(so\s|super\s|very\s|im\s|i'?m\s)*(sorry|sry|srry|soz|oops|whoops|oopsie)\b", Plain);

    // Somebody else's, a question, a joke about it, or sorry for something that is not the pull.
    private static readonly Regex Not = new(
        @"\b(not|wasn'?t|isn'?t|never)\s(my|me|on\sme)\b|\bdon'?t\sthink\s(that|it|this)\s(was|is)\sme\b|\bmissed\s(the\s|that\s)?(rc|ready)\b|\bno\smb\b|\b(was|is)\s(that|it|this)\s(me|mine|my)\b|\bthought\s(i|it\swas|that\swas)\b.*\b(but|messed)\b|\b(if|unless|maybe)\s(that|it|i)\b.*\b(me|messed)\b|\?\s*$" +
        @"|\b(brb|g2g|gtg|afk|be\sright\sback|a\ssec|food|bathroom|late|dc'?d|disconnect\w*|crash\w*|ready\scheck|wrong\schat|diff\schat|tomorrow|have\sto\s(go|leave)|gotta\s(go|leave))\b", Plain);

    public static Owning Read(string text)
    {
        // Long messages are about something else; the clear ones are a few words.
        if (string.IsNullOrWhiteSpace(text) || text.Length > 140 || Not.IsMatch(text))
            return Owning.None;
        return Clear.IsMatch(text) ? Owning.Clear : Sorry.IsMatch(text) ? Owning.Sorry : Owning.None;
    }
}
