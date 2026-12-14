using System.Text;

namespace LeakFindr.Core.Files;

/// <summary>Reading and writing CSV text (RFC 4180).</summary>
internal static class Csv
{
    private const char ByteOrderMark = (char)0xFEFF;

    /// <summary>The rows of a CSV text. Empty lines are skipped.</summary>
    public static List<string[]> Read(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;
        bool any = false;
        // A byte-order mark is not part of the first column's name.
        int start = text.Length > 0 && text[0] == ByteOrderMark ? 1 : 0;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c != '"')
                    field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                    field.Append(text[++i]);
                else
                    quoted = false;
                continue;
            }
            switch (c)
            {
                case '"':
                    quoted = any = true;
                    break;
                case ',':
                    EndField();
                    any = true;
                    break;
                case '\r':
                case '\n':
                    EndRow();
                    break;
                default:
                    field.Append(c);
                    any = true;
                    break;
            }
        }
        if (quoted)
            throw new LeakFindrException("The file ends in the middle of a quoted value, so it is incomplete.");
        EndRow();
        return rows;

        void EndField()
        {
            row.Add(field.ToString());
            field.Clear();
        }

        void EndRow()
        {
            if (any)
            {
                EndField();
                rows.Add([.. row]);
            }
            row.Clear();
            field.Clear();
            any = false;
        }
    }

    public static string Line(params string[] fields) => string.Join(',', fields.Select(Quote)) + "\r\n";

    /// <summary>Text from outside, made safe: a spreadsheet would run a value that starts like a formula.</summary>
    public static string Safe(string text) => text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + text : text;

    private static string Quote(string field) =>
        field.AsSpan().ContainsAny(",\"\r\n") ? "\"" + field.Replace("\"", "\"\"") + "\"" : field;
}
