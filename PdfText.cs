using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace FileSearch
{
    /// <summary>
    /// Text of a PDF for searching, using PdfPig.
    /// A PDF stores letters in drawing order, and Hebrew often comes out reversed ("םולש").
    /// So each line is rebuilt in visual order (left to right on the page), and lines that contain
    /// Hebrew/Arabic are added a second time reversed, which is the right-to-left reading order.
    /// A search then matches whichever of the two is correct for that file.
    /// Scanned PDFs (images only) have no text and will not match.
    /// Some fonts map a letter to a private-use character (e.g. נ in the David font becomes U+F8FF);
    /// SearchEngine then lets each letter of the search text also match such a character.
    /// </summary>
    public static class PdfText
    {
        public static string Extract(string path, CancellationToken ct)
        {
            using var doc = PdfDocument.Open(path, new ParsingOptions { UseLenientParsing = true, SkipMissingFonts = true });
            var sb = new StringBuilder();
            foreach (var page in doc.GetPages())
            {
                if (ct.IsCancellationRequested) return null;
                foreach (var line in VisualLines(page))
                {
                    sb.Append(line).Append('\n');
                    if (HasRtl(line)) sb.Append(Reverse(line)).Append('\n');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Lines built straight from the letters (PdfPig's word splitter cuts Hebrew words in the middle):
        /// letters on the same baseline, sorted left to right, keeping the PDF's own spaces and adding
        /// a space only where there is a visible gap (for PDFs that draw no space characters).
        /// </summary>
        static IEnumerable<string> VisualLines(Page page)
        {
            var lines = new List<List<Letter>>();
            foreach (var l in page.Letters.Where(l => !string.IsNullOrEmpty(l.Value)).OrderByDescending(l => l.StartBaseLine.Y))
            {
                var line = lines.Count > 0 ? lines[lines.Count - 1] : null;
                double tolerance = Math.Max(1.0, Math.Min(l.BoundingBox.Height, 20) * 0.4);
                if (line != null && Math.Abs(line[0].StartBaseLine.Y - l.StartBaseLine.Y) <= tolerance)
                    line.Add(l);
                else
                    lines.Add(new List<Letter> { l });
            }

            foreach (var line in lines)
            {
                var sb = new StringBuilder();
                Letter prev = null;
                foreach (var l in line.OrderBy(l => l.StartBaseLine.X))
                {
                    bool isSpace = string.IsNullOrWhiteSpace(l.Value);
                    bool lastIsSpace = sb.Length == 0 || sb[sb.Length - 1] == ' ';
                    if (isSpace)
                    {
                        if (!lastIsSpace) sb.Append(' ');
                    }
                    else
                    {
                        // "Fake bold": the same letter drawn twice at almost the same spot.
                        if (prev != null && prev.Value == l.Value &&
                            Math.Abs(l.StartBaseLine.X - prev.StartBaseLine.X) < 0.3 * Math.Max(Math.Abs(l.Width), 0.5))
                            continue;

                        if (prev != null && !lastIsSpace)
                        {
                            double gap = l.StartBaseLine.X - prev.EndBaseLine.X;
                            if (gap > 0.3 * Math.Max(Math.Abs(prev.Width), Math.Abs(l.Width))) sb.Append(' ');
                        }
                        sb.Append(l.Value);
                    }
                    prev = isSpace ? prev : l;
                }
                var text = sb.ToString().Trim();
                if (text.Length > 0) yield return text;
            }
        }

        public static bool HasPrivateUse(string s)
        {
            foreach (char ch in s)
                if (ch >= 0xE000 && ch <= 0xF8FF) return true;
            return false;
        }

        static bool HasRtl(string s)
        {
            foreach (char ch in s)
                if ((ch >= 0x0590 && ch <= 0x08FF) || (ch >= 0xFB1D && ch <= 0xFDFF) || (ch >= 0xFE70 && ch <= 0xFEFF))
                    return true;
            return false;
        }

        static string Reverse(string s)
        {
            var a = s.ToCharArray();
            Array.Reverse(a);
            for (int i = 0; i < a.Length; i++)
                a[i] = a[i] switch { '(' => ')', ')' => '(', '[' => ']', ']' => '[', '{' => '}', '}' => '{', '<' => '>', '>' => '<', _ => a[i] };
            return new string(a);
        }
    }
}
