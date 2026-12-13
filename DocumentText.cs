using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;

namespace FileSearch
{
    /// <summary>Extracts the plain text of Word and PDF documents so "Containing text" can search inside them.</summary>
    public static class DocumentText
    {
        public static bool IsDocx(string ext) =>
            ext.Equals(".docx", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".docm", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".dotx", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".dotm", StringComparison.OrdinalIgnoreCase);

        public static bool IsDoc(string ext) =>
            ext.Equals(".doc", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".dot", StringComparison.OrdinalIgnoreCase);

        public static bool IsPdf(string ext) => ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase);

        public static bool IsDocument(string ext) => IsDocx(ext) || IsDoc(ext) || IsPdf(ext);

        /// <summary>Text of a .doc/.docx/.pdf file, or null when it is not one or cannot be read.</summary>
        public static string Extract(string path, CancellationToken ct = default)
        {
            string ext = Path.GetExtension(path);
            try
            {
                if (IsDocx(ext)) return Docx(path);
                if (IsDoc(ext)) return WordBinary.ExtractText(path);
                if (IsPdf(ext)) return PdfText.Extract(path, ct);
            }
            catch { /* corrupt, encrypted or locked file */ }
            return null;
        }

        // ───────────────────────── .docx: ZIP + WordprocessingML ─────────────────────────

        const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        static string Docx(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            var sb = new StringBuilder();

            // Body first, then headers, footers, footnotes, endnotes and comments.
            var parts = zip.Entries
                .Where(e => e.FullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                .Where(e =>
                {
                    var n = e.FullName.Substring(5).ToLowerInvariant();
                    return n == "document.xml" || n.StartsWith("header") || n.StartsWith("footer") ||
                           n == "footnotes.xml" || n == "endnotes.xml" || n == "comments.xml";
                })
                .OrderBy(e => e.FullName.Equals("word/document.xml", StringComparison.OrdinalIgnoreCase) ? 0 : 1);

            foreach (var part in parts)
            {
                using var s = part.Open();
                AppendWordXml(s, sb);
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Word splits text into many &lt;w:t&gt; runs (a single word can be cut in two), so runs are
        /// joined and each paragraph ends with a newline. Deleted tracked text and field codes are skipped.
        /// </summary>
        static void AppendWordXml(Stream s, StringBuilder sb)
        {
            using var xr = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (!xr.EOF)
            {
                if (xr.NodeType == XmlNodeType.Element && xr.NamespaceURI == W)
                {
                    switch (xr.LocalName)
                    {
                        case "t":
                            sb.Append(xr.ReadElementContentAsString());
                            continue;               // already positioned on the next node
                        case "tab":
                            sb.Append('\t');
                            break;
                        case "br":
                        case "cr":
                            sb.Append('\n');
                            break;
                    }
                }
                else if (xr.NodeType == XmlNodeType.EndElement && xr.LocalName == "p" && xr.NamespaceURI == W)
                {
                    sb.Append('\n');
                }
                xr.Read();
            }
        }

    }
}
