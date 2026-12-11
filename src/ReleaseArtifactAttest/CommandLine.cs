namespace ReleaseArtifactAttest;

/// <summary>
/// Minimal argument parser: positional arguments plus <c>--name value</c> options and boolean flags.
/// </summary>
public sealed class ParsedArgs
{
    private static readonly HashSet<string> s_flags = new(StringComparer.Ordinal) { "--force", "--json", "--follow-symlinks", "--ignore-untracked", "--allow-empty" };

    private readonly Dictionary<string, List<string>> _options = new(StringComparer.Ordinal);

    public List<string> Positional { get; } = [];

    public static ParsedArgs Parse(IEnumerable<string> args)
    {
        var result = new ParsedArgs();
        using var e = args.GetEnumerator();
        var endOfOptions = false;
        while (e.MoveNext())
        {
            var arg = e.Current;
            if (endOfOptions || !(arg.StartsWith('-') && arg.Length > 1))
            {
                result.Positional.Add(arg);
                continue;
            }

            if (arg == "--")
            {
                endOfOptions = true;
                continue;
            }

            var eq = arg.IndexOf('=', StringComparison.Ordinal);
            var name = Alias(eq >= 0 ? arg[..eq] : arg);
            var inline = eq >= 0 ? arg[(eq + 1)..] : null;

            if (s_flags.Contains(name))
            {
                if (inline is null || inline.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    result.Record(name, "true");
                }
                else if (!inline.Equals("false", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException($"Option {name} does not take a value.");
                }

                continue;
            }

            string value;
            if (inline is not null)
            {
                if (inline.Length == 0)
                {
                    throw new ArgumentException($"Option {name} requires a value.");
                }

                value = inline;
            }
            else if (!e.MoveNext() || e.Current.StartsWith("--", StringComparison.Ordinal))
            {
                throw new ArgumentException($"Option {name} requires a value.");
            }
            else
            {
                value = e.Current;
            }

            result.Record(name, value);
        }

        return result;
    }

    private static string Alias(string name) => name switch
    {
        "-o" => "--output",
        "-k" => "--key",
        "-m" => "--manifest",
        _ => name,
    };

    private void Record(string name, string value)
    {
        if (!_options.TryGetValue(name, out var list))
        {
            _options[name] = list = [];
        }

        list.Add(value);
    }

    public string? Get(string name) => _options.TryGetValue(name, out var v) ? v[^1] : null;

    public IReadOnlyList<string> GetAll(string name) => _options.TryGetValue(name, out var v) ? v : [];

    public bool Has(string name) => _options.ContainsKey(name);

    public IReadOnlyCollection<string> OptionNames => _options.Keys;

    public string Require(string name) => Get(name) ?? throw new ArgumentException($"Missing required option {name}.");
}
