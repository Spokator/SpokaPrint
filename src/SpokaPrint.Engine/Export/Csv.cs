using System.Text;

namespace SpokaPrint.Engine.Export;

/// <summary>Écriture CSV (RFC 4180) : UTF-8 avec BOM, ouvert correctement par Excel ; champs protégés contre les formules.</summary>
public static class Csv
{
    public static string Escape(string? value, char delimiter)
    {
        var v = value ?? "";
        // Un champ commençant par = + - @ serait interprété comme une formule par un tableur (injection CSV).
        if (v.Length > 0 && v[0] is '=' or '+' or '-' or '@' && !double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
            v = "'" + v;
        var needsQuotes = v.IndexOfAny(new[] { delimiter, '"', '\r', '\n' }) >= 0 || v != v.Trim();
        return needsQuotes ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }

    public static string Build(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows, char delimiter = ';')
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(delimiter, headers.Select(h => Escape(h, delimiter)))).Append("\r\n");
        foreach (var row in rows)
            sb.Append(string.Join(delimiter, row.Select(c => Escape(c, delimiter)))).Append("\r\n");
        return sb.ToString();
    }

    public static void Write(string path, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows, char delimiter = ';')
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, Build(headers, rows, delimiter), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }
}
