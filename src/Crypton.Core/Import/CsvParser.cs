using System.Text;
using Crypton.Core.Model;

namespace Crypton.Core.Import;

/// <summary>RFC 4180 uyumlu CSV ayrıştırıcı: tırnaklar, kaçışlı tırnaklar, çok satırlı alanlar, , ; ve sekme ayırıcıları.</summary>
public static class CsvParser
{
    public static char DetectDelimiter(string text)
    {
        var counts = new Dictionary<char, int> { [','] = 0, [';'] = 0, ['\t'] = 0 };
        var inQuotes = false;
        foreach (var c in text)
        {
            if (c == '"') inQuotes = !inQuotes;
            else if (!inQuotes && (c == '\n' || c == '\r')) break;
            else if (!inQuotes && counts.ContainsKey(c)) counts[c]++;
        }
        return counts.OrderByDescending(kv => kv.Value).First().Value == 0 ? ',' : counts.OrderByDescending(kv => kv.Value).First().Key;
    }

    public static List<string[]> Parse(string text, char? delimiter = null, int maxRows = ImportLimits.MaxRecords + 1)
    {
        var d = delimiter ?? DetectDelimiter(text);
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var fieldStarted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
                if (field.Length > ImportLimits.MaxFieldChars) throw new CryptonException($"Satır {rows.Count + 1}: alan çok uzun.");
                continue;
            }
            if (c == '"' && !fieldStarted) { inQuotes = true; fieldStarted = true; }
            else if (c == d) { row.Add(field.ToString()); field.Clear(); fieldStarted = false; }
            else if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString()); field.Clear(); fieldStarted = false;
                if (!(row.Count == 1 && row[0].Length == 0)) rows.Add(row.ToArray());
                row.Clear();
                if (rows.Count > maxRows) throw new CryptonException($"Dosya {ImportLimits.MaxRecords} kayıt sınırını aşıyor.");
            }
            else { field.Append(c); fieldStarted = true; }
        }
        if (inQuotes) throw new CryptonException("CSV dosyası bozuk: kapanmamış tırnak işareti var.");
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            if (!(row.Count == 1 && row[0].Length == 0)) rows.Add(row.ToArray());
        }
        return rows;
    }
}
