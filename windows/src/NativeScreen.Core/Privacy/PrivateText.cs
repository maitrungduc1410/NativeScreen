using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NativeScreen.Core;

/// <summary>What counts as private in a line of text, and where it is in the picture (spec/06 ADR-127). Pure.</summary>
public static class PrivateText
{
    private const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>`NAME=value` and `name: value` where the name ends in a word for a secret. Group 1 is the separator, 2 the value.</summary>
    private static readonly Regex NamedSecret = new(
        "(?:(?<![A-Za-z])pass|(?-i:Pass)|password|passwd|passphrase|passcode|pwd|secret|token|credentials?"
        + "|(?:api|access|secret|private|auth|encryption|signing|master)[ _-]?key(?:[ _-]?id)?)"
        + "[\"'`]?\\s*-?(:=|=>|=(?!=)|:(?!:))\\s*[\"'`]?([^\\s\"'`,;]+)",
        IgnoreCase);

    /// <summary>The same for `UPPER_CASE` names with the `=` read as a dash, which recognition does now and then.</summary>
    private static readonly Regex NamedSecretWithDash = new(
        "\\b[A-Z0-9]+_(?:[A-Z0-9]+_)*(?:PASS|PASSWORD|PWD|SECRET|TOKEN|KEY)([-–—])([^\\s\"'`,;]{6,})",
        RegexOptions.CultureInvariant);

    /// <summary>Values that say a secret is missing, or that name a type or a variable instead of holding one.</summary>
    private static readonly HashSet<string> PlainValues =
    [
        "null", "nil", "none", "undefined", "true", "false", "string", "str", "text", "number", "int", "bool", "boolean",
        "any", "object", "required", "optional",
        // Windows reads the letter l as the digit 1 in some fonts.
        "nu11", "ni1"
    ];

    private static readonly string[] VariablePrefixes = ["process.env", "import.meta", "os.environ", "env."];

    /// <summary>Patterns whose last group, or whole match without groups, is private.</summary>
    private static readonly Regex[] Patterns =
    [
        // Email addresses
        new("[A-Z0-9._%+-]+@[A-Z0-9.-]+\\.[A-Z]{2,}", IgnoreCase),
        // Keys and tokens with a known prefix, JSON web tokens. An underscore can be read as a space.
        new(
            "\\b(?:sk-[a-zA-Z0-9_-]{12,}|[prs]k[_ ](?:live|test)[_ ]-?[a-zA-Z0-9]{12,}|whsec[_ ]-?[a-zA-Z0-9]{12,}"
            + "|gh[pousr][_ ][A-Za-z0-9_]{16,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,}"
            + "|AIza[0-9A-Za-z\\-_]{25,}|A[KS]IA[0-9A-Z]{16}|xox[baprs]-[0-9a-zA-Z-]{10,}"
            + "|eyJ[A-Za-z0-9_-]{16,}\\.[A-Za-z0-9_-]{16,}(?:\\.[A-Za-z0-9_-]+)?)",
            IgnoreCase),
        new("\\bBearer\\s+([A-Za-z0-9._~+/=-]{12,})", IgnoreCase),
        // The password in scheme://user:password@host
        new("://[^\\s:/@]+:([^\\s/@]+)@", IgnoreCase),
        // Letters that could not be read, where a value belongs
        new("[_=:/@]\\s*(\\S*" + UnreadInk.Letter + "{3,}\\S*)", IgnoreCase)
    ];

    private static readonly Regex[] NumberPatterns =
    [
        // Card numbers (13 to 19 digits, with spaces or dashes). Editors draw spaces in a selection as dots.
        new("\\b(?:\\d[ •·-]*?){13,19}\\b", IgnoreCase),
        // Phone numbers
        new("(?:\\+?\\d{1,3}[\\s.•·-]{0,2})?\\(?\\d{3}\\)?[\\s.•·-]{1,2}\\d{3}[\\s.•·-]{1,2}\\d{4}\\b", IgnoreCase)
    ];

    /// <summary>The private parts of one line, in order and without overlaps.</summary>
    public static List<(int Start, int End)> Ranges(string line, IEnumerable<string> customPhrases)
    {
        var found = new List<(int Start, int End)>();
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        foreach (var phrase in customPhrases)
        {
            for (var from = 0; phrase.Length > 0 && from < line.Length;)
            {
                var at = compare.IndexOf(line.AsSpan(from), phrase, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace, out var length);
                if (at < 0 || length <= 0)
                {
                    break;
                }

                found.Add((from + at, from + at + length));
                from += at + length;
            }
        }

        void Add(Group group) => found.Add((group.Index, group.Index + group.Length));
        // Windows reads a zero with a stroke as this letter.
        var plain = line.Replace('ø', '0').Replace('Ø', '0');
        foreach (var pattern in Patterns)
        {
            foreach (Match match in pattern.Matches(plain))
            {
                Add(match.Groups[^1]);
            }
        }

        var numbers = WithDigits(line);
        foreach (var pattern in NumberPatterns)
        {
            foreach (Match match in pattern.Matches(numbers))
            {
                Add(match);
            }
        }

        foreach (Match match in NamedSecret.Matches(line).Concat(NamedSecretWithDash.Matches(line)))
        {
            if (!IsSecretValue(match.Groups[2].Value, match.Groups[1].Value == ":"))
            {
                continue;
            }

            Add(match.Groups[2]);
            // A value in a settings file has no spaces, but recognition can put some in: KEY=sk live abc. Up to a comment.
            var isSetting = match.Groups[1].Value == "=" && match.Groups[1].Index + 1 == match.Groups[2].Index && !line[..match.Groups[1].Index].Any(char.IsLower);
            if (isSetting)
            {
                var end = line.IndexOf(" #", match.Groups[2].Index, StringComparison.Ordinal);
                found.Add((match.Groups[2].Index, end < 0 ? line.TrimEnd().Length : end));
            }
        }

        var merged = new List<(int Start, int End)>();
        foreach (var range in found.Where(range => range.End > range.Start).OrderBy(range => range.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    /// <summary>Whether a value found once is worth looking for everywhere else in the recording. Common words are not.</summary>
    public static bool IsDistinctive(string value) => value.Length >= 8 && value.Any(char.IsDigit) && value.Any(char.IsLetter);

    // Windows reads a zero with a stroke as ø or e: 212-555-e187. In a word that is nearly all digits, those are digits.
    private static string WithDigits(string line)
    {
        var text = line.ToCharArray();
        for (var start = 0; start < text.Length;)
        {
            var end = start;
            var (digits, others) = (0, 0);
            while (end < text.Length && !char.IsWhiteSpace(text[end]))
            {
                digits += char.IsAsciiDigit(text[end]) ? 1 : 0;
                others += char.IsLetter(text[end]) ? 1 : 0;
                end++;
            }

            if (others > 0 && digits >= others * 3)
            {
                for (var index = start; index < end; index++)
                {
                    text[index] = text[index] switch
                    {
                        'ø' or 'Ø' or 'ß' or 'o' or 'O' or 'e' => '0',
                        'l' or 'I' => '1',
                        _ => text[index]
                    };
                }
            }

            start = end + 1;
        }

        return new string(text);
    }

    private static bool IsSecretValue(string value, bool afterColon)
    {
        var word = value.ToLowerInvariant().Trim('?', '!', '.', ')', '}', ']', '>');
        if (word.Length < (afterColon ? 5 : 3) || PlainValues.Contains(word))
        {
            return false;
        }

        // `token = readToken()`, `secret: process.env.SECRET`, `$TOKEN`, `<your token>` hold no secret.
        return !value.Contains('(') && value[0] is not ('$' or '<' or '{') && !VariablePrefixes.Any(prefix => word.StartsWith(prefix, StringComparison.Ordinal));
    }

    // MARK: From recognized words to boxes

    /// <summary>A recognized word with its box in the whole frame.</summary>
    public readonly record struct Word(string Text, PrivateBox Box);

    /// <summary>
    /// The private parts of the recognized lines of one frame. `signs` were taken out of the picture before it was read
    /// (`ReadingAids`) and are put back here; `aspect` is width / height of the frame.
    /// </summary>
    public static List<PrivateTextScanner.Hit> Hits(IEnumerable<IReadOnlyList<Word>> lines, IReadOnlyList<Word> signs, double aspect, IReadOnlyCollection<string> customPhrases)
    {
        var hits = new List<PrivateTextScanner.Hit>();
        foreach (var line in Joined(lines, aspect))
        {
            var words = WithSigns(line, signs, aspect);
            var height = words.Max(word => word.Box.Height);
            var text = new StringBuilder();
            var starts = new int[words.Count];
            for (var index = 0; index < words.Count; index++)
            {
                if (index > 0 && !IsSign(words[index]) && !IsSign(words[index - 1]) && (words[index].Box.X - words[index - 1].Box.MaxX) * aspect > height * 0.375)
                {
                    // Recognition also splits at a dot. Those parts are closer together than words are.
                    text.Append(' ');
                }

                starts[index] = text.Length;
                text.Append(words[index].Text);
            }

            var whole = text.ToString();
            foreach (var (start, end) in Ranges(whole, customPhrases))
            {
                PrivateBox? covered = null;
                for (var index = 0; index < words.Count; index++)
                {
                    var word = words[index];
                    var from = Math.Max(0, start - starts[index]);
                    var to = Math.Min(word.Text.Length, end - starts[index]);
                    if (from < to)
                    {
                        var part = Part(word, from, to);
                        covered = covered?.Union(part) ?? part;
                    }
                }

                if (covered is { } box)
                {
                    hits.Add(new PrivateTextScanner.Hit(whole[start..end], box));
                }
            }
        }

        return hits;
    }

    private static bool IsSign(Word word) => word.Text is "_" or "=";

    // The words of a line with the signs between them, and with those in the middle of a word where they belong.
    private static List<Word> WithSigns(List<Word> line, IReadOnlyList<Word> signs, double aspect)
    {
        var height = line.Max(word => word.Box.Height);
        var room = height / aspect * 1.2;
        var (left, right) = (line[0].Box.X - room, line[^1].Box.MaxX + room);
        var words = new List<Word>(line);
        foreach (var sign in signs.Where(sign => sign.Box.MidX > left && sign.Box.MidX < right && Math.Abs(sign.Box.MidY - line[0].Box.MidY) < height * 0.8))
        {
            var at = words.FindIndex(word => word.Box.X < sign.Box.MidX && word.Box.MaxX > sign.Box.MidX);
            if (at < 0 || IsSign(words[at]))
            {
                words.Add(sign);
                continue;
            }

            // The word was read across the gap.
            var word = words[at];
            var letters = (int)Math.Round(word.Text.Length * (sign.Box.MidX - word.Box.X) / word.Box.Width);
            words.RemoveAt(at);
            words.Add(sign);
            if (letters > 0)
            {
                words.Add(new Word(word.Text[..letters], word.Box with { Width = Math.Max(0, sign.Box.X - word.Box.X) }));
            }

            if (letters < word.Text.Length)
            {
                words.Add(new Word(word.Text[letters..], PrivateBox.Between(Math.Min(sign.Box.MaxX, word.Box.MaxX), word.Box.Y, word.Box.MaxX, word.Box.MaxY)));
            }
        }

        words.Sort((a, b) => a.Box.MidX.CompareTo(b.Box.MidX));
        return words;
    }

    // Recognition can split one line in two, at a text cursor for example. Pieces next to each other are read as one.
    private static List<List<Word>> Joined(IEnumerable<IReadOnlyList<Word>> lines, double aspect)
    {
        var joined = new List<List<Word>>();
        foreach (var piece in lines.Where(line => line.Count > 0).OrderBy(line => line[0].Box.X))
        {
            var box = piece[0].Box;
            var height = piece.Max(word => word.Box.Height);
            var line = joined.Find(line =>
            {
                var last = line[^1].Box;
                var other = line.Max(word => word.Box.Height);
                var gap = (box.X - last.MaxX) * aspect;
                return Math.Abs(box.MidY - last.MidY) < Math.Min(height, other) * 0.4 && gap > -other * 0.5 && gap < other * 1.4;
            });
            if (line is null)
            {
                joined.Add([.. piece]);
            }
            else
            {
                line.AddRange(piece);
            }
        }

        return joined;
    }

    /// <summary>
    /// Recognition only knows where whole words are, and `API_KEY=value` is one word to it. The part before the value is cut off
    /// by its share of the word's width, in a fixed-width and in a proportional font, whichever keeps more.
    /// </summary>
    private static PrivateBox Part(Word word, int from, int to)
    {
        double length = word.Text.Length;
        var width = TextWidth(word.Text);
        // One character of room, since letters are not all as wide as the font guess says.
        double Cut(string text) => text.Length == 0 ? 0 : Math.Max(0, Math.Min(text.Length / length, TextWidth(text) / width) - 1 / length);
        var left = Cut(word.Text[..from]);
        var right = Cut(word.Text[to..]);
        return word.Box with { X = word.Box.X + word.Box.Width * left, Width = word.Box.Width * Math.Max(0, 1 - left - right) };
    }

    // About how wide the letters are in a proportional interface font, in ems.
    private static double TextWidth(string text)
    {
        var width = 0.0;
        foreach (var letter in text)
        {
            width += letter switch
            {
                'i' or 'l' or 'j' or 'I' or '.' or ',' or ':' or ';' or '\'' or '|' or '!' => 0.25,
                't' or 'f' or 'r' or '(' or ')' or '[' or ']' or '{' or '}' or '/' or '\\' or '-' or '"' or '`' or ' ' => 0.36,
                'm' or 'w' or 'M' or 'W' or '@' or '%' => 0.88,
                '=' or '+' or '<' or '>' or '~' or '#' => 0.66,
                >= 'A' and <= 'Z' => 0.64,
                _ => 0.55
            };
        }

        return width;
    }
}
