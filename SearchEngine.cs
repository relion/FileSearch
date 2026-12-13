using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace FileSearch
{
    public enum DateKind { Modified, Created, Accessed }
    public enum DateMode { LastMonths, LastDays, Between }

    public class SearchCriteria
    {
        public string NamePattern = "";
        public string ContainingText = "";
        public List<string> Roots = new List<string>();

        public bool UseDate;
        public DateKind DateKind;
        public DateMode DateMode;
        public int LastN;
        public DateTime From, To;

        public bool UseSize;
        public bool SizeAtLeast = true;
        public long SizeKB;

        public bool UseType;
        public bool TypeUnknown;
        public HashSet<string> TypeExtensions = new HashSet<string>();
        public HashSet<string> AllKnownExtensions = new HashSet<string>();

        public bool SearchSubfolders = true;
        public bool SearchHidden;
        public bool SearchSystem;
        public bool CaseSensitive;
        public bool UseRegex;
        public bool SearchDocuments = true;   // look inside .doc/.docx/.pdf for "Containing text"

        public bool UseExclude;
        public List<string> ExcludePatterns = new List<string>();
    }

    public class ResultItem
    {
        public string Name;
        public string Folder;
        public string FullPath;
        public long Size;
        public DateTime Modified;
        public bool IsDir;
    }

    /// <summary>
    /// Folder exclusion rules. One rule per line (or several separated by ';'):
    ///   node_modules     folder name, anywhere in the tree
    ///   bak* / *_old     wildcard on the folder name (* and ? do not cross '\')
    ///   src\bin          relative path: matches any folder whose path ends with it
    ///   C:\Windows       absolute path
    ///   D:\**\cache      ** matches across several folders
    ///   re:\\\.git$      regular expression on the full folder path
    ///   # comment        ignored
    /// </summary>
    public class FolderExcluder
    {
        readonly List<Regex> nameRx = new List<Regex>();
        readonly List<Regex> pathRx = new List<Regex>();
        const RegexOptions Opt = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        public FolderExcluder(IEnumerable<string> lines)
        {
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;

                if (line.StartsWith("re:", StringComparison.OrdinalIgnoreCase))
                {
                    try { pathRx.Add(new Regex(line.Substring(3), Opt)); }
                    catch (ArgumentException ex) { throw new ArgumentException($"Invalid exclude regex \"{line}\":\n{ex.Message}"); }
                    continue;
                }

                foreach (var part in line.Split(';'))
                {
                    var p = part.Trim().Replace('/', '\\').TrimEnd('\\');
                    if (p.Length == 0) continue;
                    bool abs = p.StartsWith(@"\\") || (p.Length >= 2 && p[1] == ':');
                    if (!abs) p = p.TrimStart('\\');
                    if (p.Length == 0) continue;

                    string rx = WildcardToRegex(p);
                    if (!p.Contains('\\'))
                        nameRx.Add(new Regex("^" + rx + "$", Opt));
                    else
                        pathRx.Add(new Regex((abs ? "^" : @"(^|\\)") + rx + "$", Opt));
                }
            }
        }

        public bool IsExcluded(string fullPath, string name)
        {
            foreach (var r in nameRx)
                if (r.IsMatch(name)) return true;
            if (pathRx.Count > 0)
            {
                var p = fullPath.TrimEnd('\\');
                foreach (var r in pathRx)
                    if (r.IsMatch(p)) return true;
            }
            return false;
        }

        public static string WildcardToRegex(string w)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < w.Length; i++)
            {
                char ch = w[i];
                if (ch == '*')
                {
                    if (i + 1 < w.Length && w[i + 1] == '*') { sb.Append(".*"); i++; }
                    else sb.Append(@"[^\\]*");
                }
                else if (ch == '?') sb.Append(@"[^\\]");
                else sb.Append(Regex.Escape(ch.ToString()));
            }
            return sb.ToString();
        }
    }

    public class SearchEngine
    {
        public readonly ConcurrentQueue<ResultItem> Results = new ConcurrentQueue<ResultItem>();
        public volatile string CurrentFolder = "";
        public int FoldersScanned, FoldersExcluded, FilesScanned;

        readonly SearchCriteria c;
        readonly List<Regex> nameMatchers = new List<Regex>();
        readonly Func<string, bool> textMatch;
        readonly Regex privateUseMatch;
        readonly bool ignoreNiqqud;   // search text has no niqqud: ignore niqqud in documents

        static bool IsNiqqud(char ch) => ch >= 0x0591 && ch <= 0x05C7 && ch != 0x05BE && ch != 0x05C0 && ch != 0x05C3 && ch != 0x05C6;

        static string StripNiqqud(string s)
        {
            int i = 0;
            while (i < s.Length && !IsNiqqud(s[i])) i++;
            if (i == s.Length) return s;
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s) if (!IsNiqqud(ch)) sb.Append(ch);
            return sb.ToString();
        }
        readonly int overlap;
        readonly bool hasText;
        readonly FolderExcluder excluder;
        readonly DateTime dateMin = DateTime.MinValue, dateMax = DateTime.MaxValue;

        /// <summary>Compiles all patterns. Throws ArgumentException with a readable message on a bad pattern.</summary>
        public SearchEngine(SearchCriteria crit)
        {
            c = crit;
            const RegexOptions ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

            string np = (c.NamePattern ?? "").Trim();
            if (np.Length > 0)
            {
                if (c.UseRegex)
                    nameMatchers.Add(MakeRegex(np, ci, "file name"));
                else
                    foreach (var part in np.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var p = part.Trim();
                        if (p.Length == 0) continue;
                        // With wildcards: whole-name match. Without: "part of the name" like Windows XP.
                        string rx = (p.Contains('*') || p.Contains('?'))
                            ? "^" + FolderExcluder.WildcardToRegex(p) + "$"
                            : Regex.Escape(p);
                        nameMatchers.Add(new Regex(rx, ci));
                    }
            }

            hasText = !string.IsNullOrEmpty(c.ContainingText);
            if (hasText)
            {
                ignoreNiqqud = !c.ContainingText.Any(IsNiqqud);
                if (c.UseRegex)
                {
                    var rx = MakeRegex(c.ContainingText,
                        (c.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant,
                        "containing text");
                    textMatch = s => rx.IsMatch(s);
                    overlap = 1024;
                }
                else
                {
                    var t = c.ContainingText;
                    var cmp = c.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                    textMatch = s => s.IndexOf(t, cmp) >= 0;
                    overlap = t.Length - 1;

                    // Same text, but every letter may also be a private-use character (broken PDF fonts).
                    var sb = new StringBuilder();
                    foreach (char ch in t)
                        sb.Append(char.IsLetter(ch) ? "(?:" + Regex.Escape(ch.ToString()) + "|[-])" : Regex.Escape(ch.ToString()));
                    privateUseMatch = new Regex(sb.ToString(),
                        (c.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant);
                }
            }

            excluder = new FolderExcluder(c.UseExclude ? c.ExcludePatterns : Enumerable.Empty<string>());

            if (c.UseDate)
            {
                var now = DateTime.Now;
                switch (c.DateMode)
                {
                    case DateMode.LastMonths: dateMin = now.AddMonths(-c.LastN); break;
                    case DateMode.LastDays: dateMin = now.AddDays(-c.LastN); break;
                    default:
                        dateMin = c.From.Date;
                        dateMax = c.To.Date.AddDays(1).AddTicks(-1);
                        break;
                }
            }
        }

        static Regex MakeRegex(string pattern, RegexOptions opt, string what)
        {
            try { return new Regex(pattern, opt); }
            catch (ArgumentException ex) { throw new ArgumentException($"Invalid regular expression in {what}:\n{ex.Message}"); }
        }

        public void Run(CancellationToken ct)
        {
            var opts = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                ReturnSpecialDirectories = false,
                AttributesToSkip = (c.SearchHidden ? 0 : FileAttributes.Hidden) | (c.SearchSystem ? 0 : FileAttributes.System),
            };

            var stack = new Stack<string>();
            for (int i = c.Roots.Count - 1; i >= 0; i--) stack.Push(c.Roots[i]);

            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) return;
                var dir = stack.Pop();
                CurrentFolder = dir;
                FoldersScanned++;

                List<FileSystemInfo> entries;
                try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos("*", opts).ToList(); }
                catch { continue; }

                var subdirs = new List<string>();
                foreach (var e in entries)
                {
                    if (ct.IsCancellationRequested) return;
                    if (e is DirectoryInfo d)
                    {
                        if (excluder.IsExcluded(d.FullName, d.Name)) { FoldersExcluded++; continue; }
                        // Skip junctions/symlinks to avoid loops ("Application Data" etc.).
                        if (c.SearchSubfolders && (d.Attributes & FileAttributes.ReparsePoint) == 0)
                            subdirs.Add(d.FullName);
                        if (FolderQualifies(d)) Add(d, true);
                    }
                    else if (e is FileInfo f)
                    {
                        FilesScanned++;
                        if (FileQualifies(f, ct)) Add(f, false);
                    }
                }
                for (int i = subdirs.Count - 1; i >= 0; i--) stack.Push(subdirs[i]);
            }
        }

        void Add(FileSystemInfo e, bool isDir)
        {
            Results.Enqueue(new ResultItem
            {
                Name = e.Name,
                Folder = Path.GetDirectoryName(e.FullName) ?? "",
                FullPath = e.FullName,
                Size = isDir ? 0 : ((FileInfo)e).Length,
                Modified = e.LastWriteTime,
                IsDir = isDir,
            });
        }

        bool NameMatches(string name)
        {
            if (nameMatchers.Count == 0) return true;
            foreach (var r in nameMatchers)
                if (r.IsMatch(name)) return true;
            return false;
        }

        bool DateMatches(FileSystemInfo e)
        {
            if (!c.UseDate) return true;
            DateTime d = c.DateKind switch
            {
                DateKind.Created => e.CreationTime,
                DateKind.Accessed => e.LastAccessTime,
                _ => e.LastWriteTime,
            };
            return d >= dateMin && d <= dateMax;
        }

        bool FolderQualifies(DirectoryInfo d)
        {
            // Folders only make sense as results when no file-only filter is set.
            if (hasText || c.UseSize || c.UseType) return false;
            return NameMatches(d.Name) && DateMatches(d);
        }

        bool FileQualifies(FileInfo f, CancellationToken ct)
        {
            if (!NameMatches(f.Name)) return false;

            if (c.UseType)
            {
                string ext = f.Extension.TrimStart('.').ToLowerInvariant();
                bool ok = c.TypeUnknown ? !c.AllKnownExtensions.Contains(ext) : c.TypeExtensions.Contains(ext);
                if (!ok) return false;
            }

            if (c.UseSize)
            {
                long bytes = c.SizeKB * 1024;
                if (c.SizeAtLeast ? f.Length < bytes : f.Length > bytes) return false;
            }

            if (!DateMatches(f)) return false;

            if (hasText && !FileContains(f.FullName, ct)) return false;
            return true;
        }

        bool FileContains(string path, CancellationToken ct)
        {
            if (c.SearchDocuments)
            {
                string ext = Path.GetExtension(path);
                if (DocumentText.IsDocument(ext))
                {
                    var text = DocumentText.Extract(path, ct);
                    if (text == null) return false;
                    if (ignoreNiqqud) text = StripNiqqud(text);
                    if (textMatch(text)) return true;
                    // PDF fonts that map letters to private-use characters (see PdfText).
                    return privateUseMatch != null && DocumentText.IsPdf(ext) &&
                           PdfText.HasPrivateUse(text) && privateUseMatch.IsMatch(text);
                }
            }

            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

                var sample = new byte[(int)Math.Min(65536, fs.Length)];
                int n = ReadFull(fs, sample);
                var enc = DetectEncoding(sample, n, out bool binary);
                if (binary) return false;

                fs.Position = 0;
                using var sr = new StreamReader(fs, enc, true, 1 << 16);
                var buf = new char[1 << 16];
                string carry = "";
                int r;
                while ((r = sr.Read(buf, 0, buf.Length)) > 0)
                {
                    if (ct.IsCancellationRequested) return false;
                    string s = carry.Length == 0 ? new string(buf, 0, r) : carry + new string(buf, 0, r);
                    if (textMatch(s)) return true;
                    int keep = Math.Min(overlap, s.Length);
                    carry = keep > 0 ? s.Substring(s.Length - keep) : "";
                }
            }
            catch { /* locked / unreadable file */ }
            return false;
        }

        static int ReadFull(Stream s, byte[] buf)
        {
            int total = 0, r;
            while (total < buf.Length && (r = s.Read(buf, total, buf.Length - total)) > 0) total += r;
            return total;
        }

        /// <summary>BOM → that encoding; NUL bytes → binary (skip); valid UTF-8 → UTF-8; otherwise Windows-1255.</summary>
        static Encoding DetectEncoding(byte[] b, int n, out bool binary)
        {
            binary = false;
            if (n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8;
            if (n >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode;
            if (n >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode;

            int check = Math.Min(n, 8192);
            for (int i = 0; i < check; i++)
                if (b[i] == 0) { binary = true; return null; }

            try
            {
                new UTF8Encoding(false, true).GetDecoder().GetCharCount(b, 0, n, false);
                return new UTF8Encoding(false);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(1255);
            }
        }
    }
}
