using System.Text;
using System.Text.RegularExpressions;

namespace YBackup.Services;

internal static class HelpPdf
{
    private enum RowKind { Section, Bullet }
    private sealed record Row(RowKind Kind, string Text, bool Continuation = false);

    private static readonly string[] WinAnsi = [
        "€", "�", "‚", "ƒ", "„", "…", "†", "‡", "ˆ", "‰", "Š", "‹", "Œ", "�", "Ž", "�",
        "�", "‘", "’", "“", "”", "•", "–", "—", "˜", "™", "š", "›", "œ", "�", "ž", "Ÿ"
    ];

    public static byte[] Create(IReadOnlyList<(string Title, string Body)> sections)
    {
        static int RowHeight(Row row) => row.Kind == RowKind.Section ? 30 : row.Text.Length == 0 ? 32 : 14;
        var blocks = new List<Row[]>();
        foreach (var section in sections)
        {
            var block = new List<Row> { new(RowKind.Section, section.Title) };
            foreach (var paragraph in Regex.Split(section.Body, @"(?<=\.)\s+").Select(part => part.Trim()).Where(part => part.Length > 0))
            {
                var wrapped = Wrap(paragraph, 91).ToArray();
                for (var index = 0; index < wrapped.Length; index++)
                    block.Add(new(RowKind.Bullet, wrapped[index], index > 0));
            }
            block.Add(new(RowKind.Bullet, ""));
            blocks.Add(block.ToArray());
        }

        var pages = new List<Row[]>();
        var current = new List<Row>();
        var used = 0;
        const int contentHeight = 570;
        foreach (var block in blocks)
        {
            var blockHeight = block.Sum(RowHeight);
            if (used + blockHeight > contentHeight && current.Count > 0)
            {
                pages.Add(current.ToArray());
                current.Clear();
                used = 0;
            }
            if (blockHeight <= contentHeight)
            {
                current.AddRange(block);
                used += blockHeight;
                continue;
            }

            foreach (var row in block)
            {
                var height = RowHeight(row);
                if (used + height > contentHeight && current.Count > 0)
                {
                    pages.Add(current.ToArray());
                    current.Clear();
                    used = 0;
                }
                current.Add(row);
                used += height;
            }
        }
        if (current.Count > 0 || pages.Count == 0) pages.Add(current.ToArray());

        // Avoid leaving a tiny final page with only a wrapped continuation line.
        if (pages.Count > 1)
        {
            var lastHeight = pages[^1].Sum(RowHeight);
            var previousHeight = pages[^2].Sum(RowHeight);
            if (lastHeight < 90 && previousHeight + lastHeight <= contentHeight)
            {
                pages[^2] = pages[^2].Concat(pages[^1]).ToArray();
                pages.RemoveAt(pages.Count - 1);
            }
        }

        var objects = new List<byte[]>();
        void Add(string value) => objects.Add(Encoding.Latin1.GetBytes(value));
        Add("<< /Type /Catalog /Pages 2 0 R >>");
        Add("<< /Type /Pages /Kids [" + string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{5 + i * 2} 0 R")) + $"] /Count {pages.Count} >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        for (var pageIndex = 0; pageIndex < pages.Count; pageIndex++)
        {
            var pageObject = 5 + pageIndex * 2;
            var streamObject = pageObject + 1;
            Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {streamObject} 0 R >>");
            var commands = new StringBuilder();
            // Keep the cover heading comfortably clear of the top edge and
            // separate it from the first section heading below the blue rule.
            commands.Append("0.10 0.16 0.23 rg\nBT /F2 22 Tf 48 728 Td (YBackup) Tj ET\n");
            commands.Append("0.34 0.40 0.48 rg\nBT /F1 9 Tf 48 707 Td (GUIA DE USO  |  PROTECCION DE DATOS) Tj ET\n");
            commands.Append("0.00 0.47 0.83 RG 2 w 48 690 m 564 690 l S\n");
            var y = 660;
            foreach (var row in pages[pageIndex])
            {
                if (row.Kind == RowKind.Section)
                {
                    commands.Append("0.91 0.95 0.99 rg 48 ").Append(y - 7).Append(" 516 24 re f\n");
                    commands.Append("0.00 0.42 0.76 rg\nBT /F2 11 Tf 58 ").Append(y).Append(" Td (").Append(Escape(ToWinAnsi(row.Text))).Append(") Tj ET\n");
                    y -= 30;
                }
                else if (row.Text.Length == 0)
                {
                    y -= 32;
                }
                else
                {
                    var x = row.Continuation ? 66 : 60;
                    if (!row.Continuation) commands.Append("0.00 0.47 0.83 rg 51 ").Append(y + 2).Append(" 4 4 re f\n");
                    commands.Append("0.16 0.20 0.25 rg\nBT /F1 9 Tf ").Append(x).Append(' ').Append(y).Append(" Td (").Append(Escape(ToWinAnsi(row.Text))).Append(") Tj ET\n");
                    y -= 14;
                }
            }
            commands.Append("0.82 0.85 0.89 RG 0.7 w 48 48 m 564 48 l S\n");
            commands.Append("0.34 0.40 0.48 rg\nBT /F1 8 Tf 48 34 Td (YBackup  |  Guia de ayuda) Tj ET\n");
            commands.Append("BT /F1 8 Tf 520 34 Td (Pagina ").Append(pageIndex + 1).Append(" de ").Append(pages.Count).Append(") Tj ET\n");

            var contentBytes = Encoding.Latin1.GetBytes(commands.ToString());
            var prefix = Encoding.ASCII.GetBytes($"<< /Length {contentBytes.Length} >>\nstream\n");
            var suffix = Encoding.ASCII.GetBytes("\nendstream");
            var stream = new byte[prefix.Length + contentBytes.Length + suffix.Length];
            Buffer.BlockCopy(prefix, 0, stream, 0, prefix.Length);
            Buffer.BlockCopy(contentBytes, 0, stream, prefix.Length, contentBytes.Length);
            Buffer.BlockCopy(suffix, 0, stream, prefix.Length + contentBytes.Length, suffix.Length);
            objects.Add(stream);
        }

        using var output = new MemoryStream();
        Write(output, Encoding.ASCII.GetBytes("%PDF-1.4\n%âãÏÓ\n"));
        var offsets = new List<long> { 0 };
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            Write(output, Encoding.ASCII.GetBytes($"{i + 1} 0 obj\n"));
            Write(output, objects[i]);
            Write(output, Encoding.ASCII.GetBytes("\nendobj\n"));
        }
        var xref = output.Position;
        Write(output, Encoding.ASCII.GetBytes($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets.Skip(1)) Write(output, Encoding.ASCII.GetBytes($"{offset:0000000000} 00000 n \n"));
        Write(output, Encoding.ASCII.GetBytes($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF"));
        return output.ToArray();
    }

    private static IEnumerable<string> Wrap(string text, int limit)
    {
        var line = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + word.Length + 1 > limit)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) yield return line.ToString();
    }

    private static string ToWinAnsi(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character == '•') result.Append('\u0095');
            else if (character is >= '\u0080' and <= '\u009F') result.Append(WinAnsi[character - '\u0080']);
            else result.Append(character <= '\u00FF' ? character : '?');
        }
        return result.ToString();
    }

    private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
    private static void Write(Stream stream, byte[] bytes) => stream.Write(bytes, 0, bytes.Length);
}
