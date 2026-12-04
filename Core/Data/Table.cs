using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace CustomParts.Core
{
    // A part table: header row plus rows keyed by ID.
    public sealed class Table
    {
        public string Name; public List<string> Columns = new();
        public List<Dictionary<string, string>> Rows = new();
        public Dictionary<string, Dictionary<string, string>> ById = new();

        static readonly Regex Tr = new(@"<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline);
        static readonly Regex Td = new(@"<td[^>]*>(.*?)</td>", RegexOptions.Singleline);

        public static Table FromHtml(string name, string html)
        {
            var rows = Tr.Matches(html).Select(m => Td.Matches(m.Groups[1].Value).Select(c => WebUtility.HtmlDecode(c.Groups[1].Value).Trim()).ToList()).ToList();
            return FromRows(name, rows);
        }

        public static Table FromRows(string name, List<List<string>> rows)
        {
            var t = new Table { Name = name };
            if (rows.Count == 0) return t;
            t.Columns = rows[0];
            int idCol = t.Columns.IndexOf("ID");
            foreach (var r in rows.Skip(1))
            {
                if (r.Count <= 4) continue;
                var d = new Dictionary<string, string>();
                for (int i = 0; i < t.Columns.Count && i < r.Count; i++) d[t.Columns[i]] = r[i];
                t.Rows.Add(d);
                if (idCol >= 0 && idCol < r.Count && r[idCol].Length > 0) t.ById.TryAdd(r[idCol], d);
            }
            return t;
        }
    }
}
