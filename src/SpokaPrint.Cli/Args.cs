namespace SpokaPrint.Cli;

/// <summary>Analyse des arguments : commande, positionnels, --drapeaux et --clé valeur (ou --clé=valeur).</summary>
internal sealed class Args
{
    /// <summary>Options suivies d'une valeur. Toute autre option est un drapeau.</summary>
    internal static readonly HashSet<string> ValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "range", "ranges-file", "community", "parallel", "timeout", "csv", "json", "name", "location", "driver", "report",
        "report-dir", "group", "computer", "ip", "site", "ou", "profile", "daily", "random-delay", "startup-delay", "logon-delay",
        "max-duration", "log", "repo",
    };

    private readonly List<string> _positionals = new();
    private readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Key, string Value)> _values = new();

    public string? Command { get; }
    /// <summary>Options inconnues (signalées : une faute de frappe ne doit pas passer inaperçue dans un script).</summary>
    public List<string> Unknown { get; } = new();

    public Args(string[] args, IReadOnlySet<string>? knownFlags = null)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (Command is null && arg is "--version" or "-v" or "/version")
                Command = "version";
            else if (Command is null && arg is "--help" or "-h" or "/?" or "-?")
                Command = "help";
            else if (arg.StartsWith("--", StringComparison.Ordinal) && arg.Length > 2)
            {
                var key = arg[2..];
                var eq = key.IndexOf('=');
                if (eq > 0)
                {
                    _values.Add((key[..eq], key[(eq + 1)..]));
                    if (!ValueOptions.Contains(key[..eq])) Unknown.Add("--" + key[..eq]);
                }
                else if (ValueOptions.Contains(key))
                {
                    if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) _values.Add((key, args[++i]));
                    else MissingValue.Add("--" + key);
                }
                else
                {
                    _flags.Add(key);
                    if (knownFlags is not null && !knownFlags.Contains(key)) Unknown.Add("--" + key);
                }
            }
            else if (arg is "-h" or "/?" or "-?") _flags.Add("help");
            else if (Command is null) Command = arg.ToLowerInvariant();
            else _positionals.Add(arg);
        }
    }

    /// <summary>Options à valeur données sans valeur (« --csv » en fin de ligne).</summary>
    public List<string> MissingValue { get; } = new();

    public bool Flag(string name) => _flags.Contains(name);
    public string? Value(string name) => _values.LastOrDefault(v => v.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
    public IEnumerable<string> Values(string name) => _values.Where(v => v.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(v => v.Value);
    public string? Positional(int index) => index < _positionals.Count ? _positionals[index] : null;
    public int PositionalCount => _positionals.Count;

    public int? IntValue(string name, int min, int max)
    {
        var v = Value(name);
        if (v is null) return null;
        if (!int.TryParse(v, out var n) || n < min || n > max) throw new ArgumentException($"--{name} : valeur entière de {min} à {max} attendue (reçu « {v} »).");
        return n;
    }
}
