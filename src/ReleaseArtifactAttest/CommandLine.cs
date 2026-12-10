namespace ReleaseArtifactAttest;

/// <summary>
/// Minimal argument parser: positional arguments plus <c>--name value</c> options and boolean flags.
/// </summary>
public sealed class ParsedArgs
{
    private static readonly HashSet<string> s_flags = new(StringComparer.Ordinal) { "--force", "--json", "--follow-symlinks" };

    private readonly Dictionary<string, List<string>> _options = new(StringComparer.Ordinal);

    public List<string> Positional { get; } = [];

    public static ParsedArgs Parse(IEnumerable<string> args)
    {
        var result = new ParsedArgs();
        using var e = args.GetEnumerator();
        while (e.MoveNext())
        {
            var arg = e.Current;
            if (arg.StartsWith('-') && arg.Length > 1)
            {
                var name = arg switch
                {
                    "-o" => "--output",
                    "-k" => "--key",
                    "-m" => "--manifest",
                    _ => arg,
                };
                string value;
                var eq = name.IndexOf('=', StringComparison.Ordinal);
                if (eq > 0)
                {
                    value = name[(eq + 1)..];
                    name = name[..eq];
                }
                else if (s_flags.Contains(name))
                {
                    value = "true";
                }
                else if (!e.MoveNext())
                {
                    throw new ArgumentException($"Option {name} requires a value.");
                }
                else
                {
                    value = e.Current;
                }

                if (!result._options.TryGetValue(name, out var list))
                {
                    result._options[name] = list = [];
                }

                list.Add(value);
            }
            else
            {
                result.Positional.Add(arg);
            }
        }

        return result;
    }

    public string? Get(string name) => _options.TryGetValue(name, out var v) ? v[^1] : null;

    public IReadOnlyList<string> GetAll(string name) => _options.TryGetValue(name, out var v) ? v : [];

    public bool Has(string name) => _options.ContainsKey(name);

    public string Require(string name) => Get(name) ?? throw new ArgumentException($"Missing required option {name}.");
}
