using System.Text;

namespace Bdaey.Api.Catalog;

/// <summary>
/// Just enough CSV for a product file, and no more: RFC 4180 quoting, one record per line,
/// no dialect guessing. A file this build cannot read is refused with the line it failed
/// on rather than half read.
/// </summary>
public static class Csv
{
    /// <summary>Parses the whole file. Throws <see cref="CsvFormatException"/> on a broken record.</summary>
    public static List<CsvRecord> Parse(string text)
    {
        var records = new List<CsvRecord>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var line = 1;
        var recordLine = 1;
        var started = false;

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];

            if (inQuotes)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    if (character == '\n')
                    {
                        line++;
                    }

                    field.Append(character);
                }

                continue;
            }

            switch (character)
            {
                case '"':
                    if (!started)
                    {
                        started = true;
                    }

                    inQuotes = true;
                    break;

                case ',':
                    fields.Add(field.ToString());
                    field.Clear();
                    started = true;
                    break;

                case '\r':
                    break;

                case '\n':
                    fields.Add(field.ToString());
                    field.Clear();
                    records.Add(new CsvRecord(recordLine, fields.ToArray()));
                    fields.Clear();
                    line++;
                    recordLine = line;
                    started = false;
                    break;

                default:
                    field.Append(character);
                    started = true;
                    break;
            }
        }

        if (inQuotes)
        {
            throw new CsvFormatException(recordLine, "a quoted value is not closed");
        }

        if (field.Length > 0 || fields.Count > 0 || started)
        {
            fields.Add(field.ToString());
            records.Add(new CsvRecord(recordLine, fields.ToArray()));
        }

        return records;
    }

    /// <summary>
    /// Writes one cell. A value a spreadsheet would run as a formula is prefixed with an
    /// apostrophe: a product name is data, not something to execute when the file is
    /// opened.
    /// </summary>
    public static string Escape(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            text = "'" + text;
        }

        if (text.Contains('"') || text.Contains(',') || text.Contains('\n') || text.Contains('\r'))
        {
            text = "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }

    /// <summary>Decodes strictly: a file that is not UTF-8 is refused, not guessed at.</summary>
    public static string Decode(byte[] bytes)
    {
        try
        {
            var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
            return text.TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            throw new CsvFormatException(0, "the file is not valid UTF-8");
        }
    }
}

/// <summary>One record and the line it started on, for error messages a person can use.</summary>
public sealed record CsvRecord(int Line, string[] Fields);

/// <summary>A file this build cannot read at all.</summary>
public sealed class CsvFormatException(int line, string message) : Exception(message)
{
    public int Line { get; } = line;
}
