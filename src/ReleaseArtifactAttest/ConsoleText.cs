using System.Globalization;
using System.Text;

namespace ReleaseArtifactAttest;

/// <summary>
/// Escapes untrusted text (file names, manifest values) before it is printed to a terminal or CI log, so that
/// embedded line breaks, escape sequences and bidi overrides cannot forge or disguise a report line.
/// </summary>
internal static class ConsoleText
{
    public static string Escape(string value)
    {
        var first = -1;
        for (var i = 0; i < value.Length; i++)
        {
            if (NeedsEscape(value, i))
            {
                first = i;
                break;
            }
        }

        if (first < 0)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length + 16);
        sb.Append(value, 0, first);
        for (var i = first; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                sb.Append(c).Append(value[i + 1]);
                i++;
            }
            else if (c == '\\')
            {
                sb.Append(@"\\");
            }
            else if (NeedsEscape(value, i))
            {
                sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static bool NeedsEscape(string value, int i)
    {
        var c = value[i];
        if (c == '\\' || char.IsControl(c))
        {
            return true;
        }

        if (char.IsHighSurrogate(c))
        {
            return !(i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]));
        }

        if (char.IsLowSurrogate(c))
        {
            return !(i > 0 && char.IsHighSurrogate(value[i - 1]));
        }

        return c is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
    }
}
