using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FileSearch
{
    public class MainForm : Form
    {
        const string LocalDrives = "Local Hard Drives";

        static readonly string[] TypeNames =
            { "Audio", "Document", "Picture", "Video", "Unknown", "Custom 1", "Custom 2", "Custom 3", "Custom 4" };

        static readonly string[] BuiltInExt =
        {
            "mp3; wav; wma; flac; aac; ogg; m4a; opus; aiff; mid; midi",
            "txt; doc; docx; pdf; rtf; odt; xls; xlsx; ppt; pptx; csv; md; htm; html; srt; json; xml",
            "jpg; jpeg; png; gif; bmp; tif; tiff; webp; psd; ico; svg; heic",
            "mp4; avi; mkv; mov; wmv; flv; webm; mpg; mpeg; m4v; ts; 3gp",
        };

        const string ExcludeHelp =
            "One rule per line (or separated by ;)\r\n\r\n" +
            "  node_modules      folder name, anywhere\r\n" +
            "  bak*   *_old      wildcard on folder name\r\n" +
            "  src\\bin           path ending\r\n" +
            "  C:\\Windows        absolute folder\r\n" +
            "  D:\\**\\cache       ** crosses several folders\r\n" +
            "  re:\\\\\\.git$        regular expression on full path\r\n" +
            "  # comment         ignored";

        readonly AppSettings settings;
        readonly string startFolder;
        readonly float k;

        ComboBox cmbName, cmbText, cmbLook, cmbDateKind, cmbSizeMode, cmbType;
        Button btnSearch, btnStop, btnBrowse;
        GroupBox grpOptions;
        CheckBox chkDate, chkSize, chkType, chkExclude, chkAdvanced, chkSub, chkHidden, chkSystem, chkCase, chkRegex, chkDocs;
        Panel pnlDate, pnlSize, pnlType, pnlExclude, pnlAdv;
        RadioButton rbMonths, rbDays, rbBetween;
        NumericUpDown numMonths, numDays, numSize;
        DateTimePicker dtFrom, dtTo;
        TextBox txtTypeExt, txtExclude;
        SplitContainer split;
        ListView list;
        ImageList icons;
        ToolStripStatusLabel lblItems, lblStatus;
        ToolStripMenuItem miPanel, miToolbar, miStatusBar;
        readonly Dictionary<View, ToolStripMenuItem> viewItems = new Dictionary<View, ToolStripMenuItem>();
        readonly ToolStripMenuItem[] sortItems = new ToolStripMenuItem[4];
        ToolStrip toolStrip;
        StatusStrip statusStrip;
        ImageList iconsLarge;
        ToolStripMenuItem miThumbs;
        bool thumbMode;
        int thumbSize;
        ImageList thumbList;
        ThumbnailLoader thumbLoader;
        readonly Dictionary<string, int> thumbIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int, int> thumbPlaceholder = new Dictionary<int, int>();
        readonly ToolTip tips = new ToolTip { AutoPopDelay = 30000 };

        readonly List<ResultItem> results = new List<ResultItem>();
        readonly Dictionary<string, int> iconIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        SearchEngine engine;
        CancellationTokenSource cts;
        readonly Stopwatch watch = new Stopwatch();
        readonly System.Windows.Forms.Timer uiTimer = new System.Windows.Forms.Timer { Interval = 150 };
        int sortCol = -1;
        bool sortAsc = true;
        bool updatingTypeBox;

        public MainForm(string startFolder)
        {
            this.startFolder = startFolder;
            settings = AppSettings.Load();
            k = DeviceDpi / 96f;

            Text = "FileSearch";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(S(1040), S(720));
            MinimumSize = new Size(S(600), S(400));
            // Load from the embedded .ico so the window gets every size (16 for the title bar, 32+ for Alt+Tab).
            try
            {
                using var s = typeof(MainForm).Assembly.GetManifestResourceStream("FileSearch.app.ico");
                if (s != null) Icon = new Icon(s);
            }
            catch { }

            BuildBody();
            toolStrip = BuildToolbar();
            statusStrip = BuildStatus();
            var menu = BuildMenu();
            // Docking: last added is docked first (outermost).
            Controls.Add(split);
            Controls.Add(toolStrip);
            Controls.Add(menu);
            Controls.Add(statusStrip);
            MainMenuStrip = menu;
            AcceptButton = btnSearch;

            LoadSettingsIntoUi();
            uiTimer.Tick += (s, e) => DrainResults(false);
        }

        int S(int v) => (int)Math.Round(v * k);

        T Put<T>(Control parent, T c, int x, int y, int w = -1, int h = -1) where T : Control
        {
            c.Location = new Point(S(x), S(y));
            if (w > 0) c.Width = S(w);
            if (h > 0) c.Height = S(h);
            parent.Controls.Add(c);
            return c;
        }

        static Label Lbl(string t) => new Label { Text = t, AutoSize = true };
        static ComboBox Combo(bool fixedList = false) =>
            new ComboBox { DropDownStyle = fixedList ? ComboBoxStyle.DropDownList : ComboBoxStyle.DropDown };
        static CheckBox Chk(string t) => new CheckBox { Text = t, AutoSize = true };

        // ───────────────────────────── UI construction ─────────────────────────────

        void BuildBody()
        {
            split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
            var L = split.Panel1;
            L.AutoScroll = true;

            Put(L, Lbl("Search for files or folders:"), 8, 8);
            cmbName = Put(L, Combo(), 8, 26, 254);
            SetBaseTip(cmbName, "Part of the name, or wildcards: *.txt;*.md\r\nWith 'Use Regex syntax': a regular expression on the name.");
            Put(L, Lbl("Containing text:"), 8, 56);
            cmbText = Put(L, Combo(), 8, 74, 254);
            Put(L, Lbl("Look in:"), 8, 104);
            cmbLook = Put(L, Combo(), 8, 122, 226);
            SetBaseTip(cmbLook, "One or more folders separated by ;");
            btnBrowse = Put(L, new Button { Text = "..." }, 238, 121, 24, 25);
            tips.SetToolTip(btnBrowse, "Browse for a folder");
            btnSearch = Put(L, new Button { Text = "Search" }, 8, 156, 75, 25);
            btnStop = Put(L, new Button { Text = "Stop", Enabled = false }, 90, 156, 75, 25);

            grpOptions = Put(L, new GroupBox { Text = "Options" }, 8, 192, 254, 200);
            var G = grpOptions;

            // Date
            chkDate = Put(G, Chk("Date"), 8, 0);
            pnlDate = Put(G, new Panel(), 14, 0, 234, 134);
            cmbDateKind = Put(pnlDate, Combo(true), 0, 0, 140);
            cmbDateKind.Items.AddRange(new object[] { "files Modified", "files Created", "files Accessed" });
            rbMonths = Put(pnlDate, new RadioButton { Text = "in the last months", AutoSize = true }, 0, 31);
            numMonths = Put(pnlDate, new NumericUpDown { Maximum = 1200 }, 140, 29, 56);
            rbDays = Put(pnlDate, new RadioButton { Text = "in the last days", AutoSize = true }, 0, 57);
            numDays = Put(pnlDate, new NumericUpDown { Maximum = 100000 }, 140, 55, 56);
            rbBetween = Put(pnlDate, new RadioButton { Text = "between", AutoSize = true }, 0, 83);
            dtFrom = Put(pnlDate, new DateTimePicker { Format = DateTimePickerFormat.Short }, 90, 81, 110);
            Put(pnlDate, Lbl("and"), 52, 111);
            dtTo = Put(pnlDate, new DateTimePicker { Format = DateTimePickerFormat.Short }, 90, 107, 110);
            numMonths.ValueChanged += (s, e) => rbMonths.Checked = true;
            numDays.ValueChanged += (s, e) => rbDays.Checked = true;
            dtFrom.ValueChanged += (s, e) => rbBetween.Checked = true;
            dtTo.ValueChanged += (s, e) => rbBetween.Checked = true;

            // Size
            chkSize = Put(G, Chk("Size"), 8, 0);
            pnlSize = Put(G, new Panel(), 14, 0, 234, 30);
            cmbSizeMode = Put(pnlSize, Combo(true), 0, 2, 112);
            cmbSizeMode.Items.AddRange(new object[] { "at Least", "at Most" });
            numSize = Put(pnlSize, new NumericUpDown { Maximum = 1000000000, ThousandsSeparator = true }, 120, 2, 80);
            Put(pnlSize, Lbl("KB"), 206, 5);

            // Type
            chkType = Put(G, Chk("Type"), 8, 0);
            pnlType = Put(G, new Panel(), 14, 0, 234, 58);
            cmbType = Put(pnlType, Combo(true), 0, 2, 200);
            cmbType.Items.AddRange(TypeNames);
            txtTypeExt = Put(pnlType, new TextBox(), 0, 31, 234);
            tips.SetToolTip(txtTypeExt, "Extensions separated by ; (editable for Custom 1-4)");
            cmbType.SelectedIndexChanged += (s, e) => UpdateTypeBox();
            txtTypeExt.TextChanged += (s, e) =>
            {
                int i = cmbType.SelectedIndex;
                if (!updatingTypeBox && i >= 5) settings.CustomTypes[i - 5] = txtTypeExt.Text;
            };

            // Exclude folders (the new feature)
            chkExclude = Put(G, Chk("Exclude folders"), 8, 0);
            pnlExclude = Put(G, new Panel(), 14, 0, 234, 128);
            txtExclude = Put(pnlExclude, new TextBox
            {
                Multiline = true,
                AcceptsReturn = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
            }, 0, 2, 234, 94);
            tips.SetToolTip(txtExclude, ExcludeHelp);
            var hint = Put(pnlExclude, new Label
            {
                Text = "One rule per line. Hover here for syntax.",
                ForeColor = SystemColors.GrayText,
                AutoSize = false,
            }, 0, 99, 234, 28);
            tips.SetToolTip(hint, ExcludeHelp);

            // Advanced
            chkAdvanced = Put(G, Chk("Advanced Options"), 8, 0);
            pnlAdv = Put(G, new Panel(), 14, 0, 234, 124);
            chkSub = Put(pnlAdv, Chk("Search subfolders"), 0, 2);
            chkHidden = Put(pnlAdv, Chk("Search hidden files and folders"), 0, 22);
            chkSystem = Put(pnlAdv, Chk("Search system folders"), 0, 42);
            chkCase = Put(pnlAdv, Chk("Case sensitive"), 0, 62);
            chkRegex = Put(pnlAdv, Chk("Use Regex syntax"), 0, 82);
            chkDocs = Put(pnlAdv, Chk("Search inside doc, docx and pdf files"), 0, 102);

            foreach (var cb in new[] { chkDate, chkSize, chkType, chkExclude, chkAdvanced })
                cb.CheckedChanged += (s, e) => LayoutOptions();

            foreach (var cb in new[] { cmbName, cmbText, cmbLook }) HandleLongText(cb);

            btnSearch.Click += (s, e) => StartSearch();
            btnStop.Click += (s, e) => cts?.Cancel();
            btnBrowse.Click += (s, e) => BrowseFolder();

            // Results list
            icons = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(S(16), S(16)) };
            iconsLarge = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(S(32), S(32)) };
            list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                VirtualMode = true,
                SmallImageList = icons,
                LargeImageList = iconsLarge,
            };
            list.Columns.Add("Name", S(300));
            list.Columns.Add("Size", S(80), HorizontalAlignment.Right);
            list.Columns.Add("Date Modified", S(140));
            list.Columns.Add("In Folder", S(420));
            list.RetrieveVirtualItem += List_RetrieveVirtualItem;
            list.ColumnClick += (s, e) => SortBy(e.Column);
            list.DoubleClick += (s, e) => OpenSelected();
            list.KeyDown += List_KeyDown;
            list.ItemDrag += (s, e) => DragSelectedOut();
            list.ContextMenuStrip = BuildContextMenu();
            split.Panel2.Controls.Add(list);
        }

        // ───────────── Long text in combo boxes (long paths) ─────────────

        readonly Dictionary<Control, string> baseTips = new Dictionary<Control, string>();

        readonly List<ComboBox> tipCombos = new List<ComboBox>();
        readonly System.Windows.Forms.Timer hoverTimer = new System.Windows.Forms.Timer { Interval = 150 };
        ComboBox hoverCombo, tipShownOn;
        DateTime hoverSince;

        void SetBaseTip(Control c, string tip) => baseTips[c] = tip;

        void HandleLongText(ComboBox cb)
        {
            cb.DropDown += (s, e) => { FitDropDownWidth(cb); HideComboTip(); };
            tipCombos.Add(cb);
            if (tipCombos.Count == 1)
            {
                hoverTimer.Tick += (s, e) => HoverTick();
                hoverTimer.Start();
            }
        }

        // The standard ToolTip does not fire reliably over a combo's edit area, so hovering is
        // detected here: after 500 ms over a combo, its tip (full text when it is cut off) is shown.
        void HoverTick()
        {
            ComboBox over = null;
            if (ActiveForm == this)
                foreach (var cb in tipCombos)
                    if (cb.Visible && !cb.DroppedDown && cb.RectangleToScreen(cb.ClientRectangle).Contains(Cursor.Position))
                        over = cb;

            if (over != hoverCombo)
            {
                HideComboTip();
                hoverCombo = over;
                hoverSince = DateTime.Now;
                return;
            }
            if (over == null || tipShownOn == over || (DateTime.Now - hoverSince).TotalMilliseconds < 500) return;

            string tip = ComboTipText(over);
            if (string.IsNullOrEmpty(tip)) return;
            tips.Show(tip, over, 0, over.Height + S(2), 20000);
            tipShownOn = over;
        }

        void HideComboTip()
        {
            if (tipShownOn != null) tips.Hide(tipShownOn);
            tipShownOn = null;
        }

        /// <summary>Makes the open list as wide as its longest item (up to the screen edge).</summary>
        void FitDropDownWidth(ComboBox cb)
        {
            int widest = 0;
            foreach (var item in cb.Items)
                widest = Math.Max(widest, TextRenderer.MeasureText(item.ToString(), cb.Font).Width);
            int wanted = widest + SystemInformation.VerticalScrollBarWidth + S(8);
            int maxW = Screen.FromControl(cb).WorkingArea.Right - cb.PointToScreen(Point.Empty).X - S(4);
            cb.DropDownWidth = Math.Max(cb.Width, Math.Min(wanted, maxW));
        }

        /// <summary>When the text does not fit in the box, the tip shows it in full.</summary>
        string ComboTipText(ComboBox cb)
        {
            baseTips.TryGetValue(cb, out var baseTip);
            int room = cb.Width - SystemInformation.VerticalScrollBarWidth - S(6);
            bool tooLong = cb.Text.Length > 0 && TextRenderer.MeasureText(cb.Text, cb.Font).Width > room;
            if (!tooLong) return baseTip;
            return string.IsNullOrEmpty(baseTip) ? cb.Text : cb.Text + "\r\n\r\n" + baseTip;
        }

        void LayoutOptions()
        {
            int y = 22;
            void Place(CheckBox cb, Panel p)
            {
                cb.Location = new Point(S(8), S(y));
                y += 24;
                p.Visible = cb.Checked;
                if (cb.Checked)
                {
                    p.Location = new Point(S(14), S(y));
                    y += (int)Math.Round(p.Height / k) + 8;
                }
            }
            Place(chkDate, pnlDate);
            Place(chkSize, pnlSize);
            Place(chkType, pnlType);
            Place(chkExclude, pnlExclude);
            Place(chkAdvanced, pnlAdv);
            grpOptions.Height = S(y + 4);
        }

        MenuStrip BuildMenu()
        {
            var m = new MenuStrip();

            var file = new ToolStripMenuItem("&File");
            file.DropDownItems.Add(new ToolStripMenuItem("&New Search", null, (s, e) => NewSearch(), Keys.Control | Keys.N));
            file.DropDownItems.Add(new ToolStripMenuItem("&Save Results...", null, (s, e) => ExportCsv(), Keys.Control | Keys.S));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (s, e) => Close()));

            // Ctrl+C / Ctrl+A are handled by the list itself, so they still work in text boxes.
            var edit = new ToolStripMenuItem("&Edit");
            edit.DropDownItems.Add(new ToolStripMenuItem("&Copy Full Path", null, (s, e) => CopySelected(true)) { ShortcutKeyDisplayString = "Ctrl+C" });
            edit.DropDownItems.Add(new ToolStripMenuItem("Copy &Name", null, (s, e) => CopySelected(false)));
            edit.DropDownItems.Add(new ToolStripMenuItem("Select &All", null, (s, e) => SelectAll()) { ShortcutKeyDisplayString = "Ctrl+A" });

            var view = new ToolStripMenuItem("&View");
            miToolbar = new ToolStripMenuItem("&Toolbar", null, (s, e) => SetBars(!toolStrip.Visible, statusStrip.Visible)) { Checked = true };
            miStatusBar = new ToolStripMenuItem("Status &Bar", null, (s, e) => SetBars(toolStrip.Visible, !statusStrip.Visible)) { Checked = true };
            miPanel = new ToolStripMenuItem("&Search Panel", null, (s, e) => TogglePanel(), Keys.F3) { Checked = true };
            view.DropDownItems.AddRange(new ToolStripItem[] { miToolbar, miStatusBar, miPanel, new ToolStripSeparator() });

            miThumbs = new ToolStripMenuItem("T&humbnails", null, (s, e) => SetViewMode(View.LargeIcon, true));
            view.DropDownItems.Add(miThumbs);

            foreach (var (mode, label) in new[] { (View.LargeIcon, "Lar&ge Icons"), (View.SmallIcon, "S&mall Icons"), (View.List, "&List"), (View.Details, "&Details") })
            {
                var mi = new ToolStripMenuItem(label, null, (s, e) => SetViewMode(mode));
                viewItems[mode] = mi;
                view.DropDownItems.Add(mi);
            }
            view.DropDownItems.Add(new ToolStripSeparator());

            var sortMenu = new ToolStripMenuItem("Sort &Icons by");
            string[] sortNames = { "&Name", "&Size", "&Date Modified", "In &Folder" };
            for (int i = 0; i < sortNames.Length; i++)
            {
                int col = i;
                sortItems[i] = new ToolStripMenuItem(sortNames[i], null, (s, e) => SortBy(col));
                sortMenu.DropDownItems.Add(sortItems[i]);
            }
            view.DropDownItems.Add(sortMenu);
            view.DropDownItems.Add(new ToolStripSeparator());
            view.DropDownItems.Add(new ToolStripMenuItem("&Refresh", null, (s, e) => { if (cts == null && engine != null) StartSearch(); }, Keys.F5));

            var tools = new ToolStripMenuItem("&Tools");
            tools.DropDownItems.Add(new ToolStripMenuItem("&Settings...", null, (s, e) =>
            {
                using var f = new SettingsForm(settings);
                f.ShowDialog(this);
            }));
            tools.DropDownItems.Add(new ToolStripSeparator());
            tools.DropDownItems.Add(new ToolStripMenuItem("Clear Search &History", null, (s, e) => ClearHistory()));
            tools.DropDownItems.Add(new ToolStripMenuItem("Open &Settings Folder", null, (s, e) =>
            {
                Directory.CreateDirectory(AppSettings.FolderPath);
                Shell(AppSettings.FolderPath);
            }));

            var help = new ToolStripMenuItem("&Help");
            help.DropDownItems.Add(new ToolStripMenuItem("&Exclude Folders Syntax", null, (s, e) =>
                MessageBox.Show(this, ExcludeHelp, "Exclude folders", MessageBoxButtons.OK, MessageBoxIcon.Information)));
            help.DropDownItems.Add(new ToolStripMenuItem("&About", null, (s, e) => About()));

            m.Items.AddRange(new ToolStripItem[] { file, edit, view, tools, help });
            return m;
        }

        ToolStrip BuildToolbar()
        {
            var t = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
            ToolStripButton B(string text, string tip, Action a)
            {
                var b = new ToolStripButton(text) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Text };
                b.Click += (s, e) => a();
                return b;
            }
            t.Items.Add(B("New", "New search (Ctrl+N)", NewSearch));
            t.Items.Add(B("Browse", "Choose folder to look in", BrowseFolder));
            t.Items.Add(new ToolStripSeparator());
            t.Items.Add(B("Open", "Open selected item", OpenSelected));
            t.Items.Add(B("Open Folder", "Open containing folder", OpenContainingFolder));
            t.Items.Add(B("Save", "Save results to CSV (Ctrl+S)", ExportCsv));
            t.Items.Add(new ToolStripSeparator());
            t.Items.Add(B("Panel", "Show / hide search panel (F3)", TogglePanel));
            t.Items.Add(new ToolStripSeparator());
            t.Items.Add(B("?", "About", About));
            return t;
        }

        StatusStrip BuildStatus()
        {
            var s = new StatusStrip();
            lblItems = new ToolStripStatusLabel("Items") { AutoSize = false, Width = S(140), TextAlign = ContentAlignment.MiddleLeft, BorderSides = ToolStripStatusLabelBorderSides.Right };
            lblStatus = new ToolStripStatusLabel("") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            s.Items.Add(lblItems);
            s.Items.Add(lblStatus);
            return s;
        }

        ContextMenuStrip BuildContextMenu()
        {
            var c = new ContextMenuStrip();
            c.Items.Add("&Open", null, (s, e) => OpenSelected());
            c.Items.Add("Open Containing &Folder", null, (s, e) => OpenContainingFolder());
            c.Items.Add(new ToolStripSeparator());
            c.Items.Add("Copy Full &Path", null, (s, e) => CopySelected(true));
            c.Items.Add("Copy &Name", null, (s, e) => CopySelected(false));
            c.Items.Add(new ToolStripSeparator());
            c.Items.Add("Exclude This &Folder From Search", null, (s, e) => ExcludeSelectedFolder());
            c.Opening += (s, e) => e.Cancel = list.SelectedIndices.Count == 0;
            return c;
        }

        // ───────────────────────────── Settings ─────────────────────────────

        void LoadSettingsIntoUi()
        {
            RefillCombo(cmbName, settings.NameHistory, "");
            RefillCombo(cmbText, settings.TextHistory, "");
            RefillLook(string.IsNullOrEmpty(startFolder) ? settings.LastLookIn : startFolder);

            cmbDateKind.SelectedIndex = 0;
            dtFrom.Value = dtTo.Value = DateTime.Today;
            rbBetween.Checked = true;
            cmbSizeMode.SelectedIndex = 0;
            cmbType.SelectedIndex = 0;

            chkExclude.Checked = settings.UseExclude;
            txtExclude.Text = settings.ExcludeText ?? "";
            chkSub.Checked = settings.SearchSubfolders;
            chkHidden.Checked = settings.SearchHidden;
            chkSystem.Checked = settings.SearchSystem;
            chkCase.Checked = settings.CaseSensitive;
            chkRegex.Checked = settings.UseRegex;
            chkDocs.Checked = settings.SearchDocuments;
            LayoutOptions();

            if (settings.ViewMode == "Thumbnails") SetViewMode(View.LargeIcon, true);
            else SetViewMode(Enum.TryParse(settings.ViewMode, out View v) && viewItems.ContainsKey(v) ? v : View.Details);
            SetBars(settings.ShowToolbar, settings.ShowStatusBar);

            if (settings.WindowWidth > 300 && settings.WindowHeight > 200)
                Size = new Size(settings.WindowWidth, settings.WindowHeight);
            if (settings.Maximized) WindowState = FormWindowState.Maximized;
        }

        void SaveSettingsFromUi()
        {
            settings.LastLookIn = cmbLook.Text.Trim();
            settings.UseExclude = chkExclude.Checked;
            settings.ExcludeText = txtExclude.Text;
            settings.SearchSubfolders = chkSub.Checked;
            settings.SearchHidden = chkHidden.Checked;
            settings.SearchSystem = chkSystem.Checked;
            settings.CaseSensitive = chkCase.Checked;
            settings.UseRegex = chkRegex.Checked;
            settings.SearchDocuments = chkDocs.Checked;
            settings.ViewMode = thumbMode ? "Thumbnails" : list.View.ToString();
            settings.ShowToolbar = toolStrip.Visible;
            settings.ShowStatusBar = statusStrip.Visible;
            settings.Maximized = WindowState == FormWindowState.Maximized;
            var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            settings.WindowWidth = b.Width;
            settings.WindowHeight = b.Height;
            settings.Save();
        }

        static void PushHistory(List<string> hist, string v)
        {
            v = (v ?? "").Trim();
            if (v.Length == 0) return;
            hist.RemoveAll(x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase));
            hist.Insert(0, v);
            if (hist.Count > 25) hist.RemoveRange(25, hist.Count - 25);
        }

        static void RefillCombo(ComboBox cb, IEnumerable<string> items, string text)
        {
            cb.BeginUpdate();
            cb.Items.Clear();
            foreach (var i in items) cb.Items.Add(i);
            cb.Text = text;
            cb.EndUpdate();
        }

        void RefillLook(string text)
        {
            RefillCombo(cmbLook, new[] { LocalDrives }.Concat(
                settings.LookHistory.Where(h => !string.Equals(h, LocalDrives, StringComparison.OrdinalIgnoreCase))), text);
        }

        void UpdateTypeBox()
        {
            updatingTypeBox = true;
            int i = cmbType.SelectedIndex;
            if (i < 4) { txtTypeExt.Text = BuiltInExt[i]; txtTypeExt.ReadOnly = true; }
            else if (i == 4) { txtTypeExt.Text = "(any extension not in the lists above)"; txtTypeExt.ReadOnly = true; }
            else { txtTypeExt.Text = settings.CustomTypes[i - 5] ?? ""; txtTypeExt.ReadOnly = false; }
            updatingTypeBox = false;
        }

        static HashSet<string> ParseExt(string s) =>
            new HashSet<string>(
                (s ?? "").Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                         .Select(x => x.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant())
                         .Where(x => x.Length > 0),
                StringComparer.OrdinalIgnoreCase);

        void ClearHistory()
        {
            settings.NameHistory.Clear();
            settings.TextHistory.Clear();
            settings.LookHistory.Clear();
            RefillCombo(cmbName, settings.NameHistory, cmbName.Text);
            RefillCombo(cmbText, settings.TextHistory, cmbText.Text);
            RefillLook(cmbLook.Text);
            settings.Save();
        }

        // ───────────────────────────── Search ─────────────────────────────

        SearchCriteria BuildCriteria()
        {
            var c = new SearchCriteria
            {
                NamePattern = cmbName.Text.Trim(),
                ContainingText = cmbText.Text,
                UseDate = chkDate.Checked,
                DateKind = (DateKind)Math.Max(0, cmbDateKind.SelectedIndex),
                DateMode = rbMonths.Checked ? DateMode.LastMonths : rbDays.Checked ? DateMode.LastDays : DateMode.Between,
                LastN = (int)(rbMonths.Checked ? numMonths.Value : numDays.Value),
                From = dtFrom.Value <= dtTo.Value ? dtFrom.Value : dtTo.Value,
                To = dtFrom.Value <= dtTo.Value ? dtTo.Value : dtFrom.Value,
                UseSize = chkSize.Checked,
                SizeAtLeast = cmbSizeMode.SelectedIndex != 1,
                SizeKB = (long)numSize.Value,
                UseType = chkType.Checked,
                SearchSubfolders = chkSub.Checked,
                SearchHidden = chkHidden.Checked,
                SearchSystem = chkSystem.Checked,
                CaseSensitive = chkCase.Checked,
                UseRegex = chkRegex.Checked,
                SearchDocuments = chkDocs.Checked,
                UseExclude = chkExclude.Checked,
                ExcludePatterns = txtExclude.Lines.ToList(),
            };

            string look = cmbLook.Text.Trim();
            if (look.Length == 0)
                throw new ArgumentException("Please choose a folder in \"Look in\".");
            if (string.Equals(look, LocalDrives, StringComparison.OrdinalIgnoreCase))
                c.Roots = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                                   .Select(d => d.RootDirectory.FullName).ToList();
            else
                foreach (var part in look.Split(';'))
                {
                    var p = part.Trim().Trim('"');
                    if (p.Length == 0) continue;
                    if (p.Length == 2 && p[1] == ':') p += "\\";
                    if (!Directory.Exists(p)) throw new ArgumentException("Folder not found:\n" + p);
                    c.Roots.Add(p);
                }
            if (c.Roots.Count == 0) throw new ArgumentException("Please choose a folder in \"Look in\".");

            if (c.UseType)
            {
                int i = Math.Max(0, cmbType.SelectedIndex);
                c.TypeUnknown = i == 4;
                for (int j = 0; j < 4; j++) c.AllKnownExtensions.UnionWith(ParseExt(BuiltInExt[j]));
                foreach (var ct in settings.CustomTypes) c.AllKnownExtensions.UnionWith(ParseExt(ct));
                if (!c.TypeUnknown) c.TypeExtensions = ParseExt(i < 4 ? BuiltInExt[i] : settings.CustomTypes[i - 5]);
            }
            return c;
        }

        void StartSearch()
        {
            if (cts != null) return;

            SearchEngine eng;
            try { eng = new SearchEngine(BuildCriteria()); }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            PushHistory(settings.NameHistory, cmbName.Text);
            PushHistory(settings.TextHistory, cmbText.Text);
            PushHistory(settings.LookHistory, cmbLook.Text);
            RefillCombo(cmbName, settings.NameHistory, cmbName.Text);
            RefillCombo(cmbText, settings.TextHistory, cmbText.Text);
            RefillLook(cmbLook.Text);

            results.Clear();
            list.VirtualListSize = 0;
            ClearThumbs();
            sortCol = -1;

            engine = eng;
            cts = new CancellationTokenSource();
            var token = cts.Token;
            btnSearch.Enabled = false;
            btnStop.Enabled = true;
            watch.Restart();
            uiTimer.Start();

            Task.Run(() => eng.Run(token)).ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                try { BeginInvoke(new Action(() => FinishSearch(eng, t.Exception))); }
                catch (InvalidOperationException) { }
            });
        }

        void FinishSearch(SearchEngine eng, Exception ex)
        {
            uiTimer.Stop();
            watch.Stop();
            DrainResults(true);
            bool stopped = cts?.IsCancellationRequested == true;
            cts?.Dispose();
            cts = null;
            btnSearch.Enabled = true;
            btnStop.Enabled = false;

            lblStatus.Text = ex != null
                ? "Error: " + (ex.InnerException ?? ex).Message
                : $"{(stopped ? "Stopped" : "Done")} in {watch.Elapsed.TotalSeconds:0.0} s — " +
                  $"{eng.FoldersScanned:N0} folders scanned, {eng.FoldersExcluded:N0} excluded, {eng.FilesScanned:N0} files checked";
        }

        void DrainResults(bool final)
        {
            if (engine == null) return;
            int added = 0;
            while (engine.Results.TryDequeue(out var r)) { results.Add(r); added++; }
            if (added > 0) list.VirtualListSize = results.Count;
            lblItems.Text = $"{results.Count:N0} items";
            if (!final) lblStatus.Text = "Searching: " + engine.CurrentFolder;
        }

        void NewSearch()
        {
            cts?.Cancel();
            cmbName.Text = "";
            cmbText.Text = "";
            results.Clear();
            list.VirtualListSize = 0;
            ClearThumbs();
            lblItems.Text = "Items";
            lblStatus.Text = "";
            cmbName.Focus();
        }

        void BrowseFolder()
        {
            using var dlg = new FolderBrowserDialog { ShowNewFolderButton = false };
            var cur = cmbLook.Text.Split(';')[0].Trim();
            if (Directory.Exists(cur)) dlg.SelectedPath = cur;
            if (dlg.ShowDialog(this) == DialogResult.OK) cmbLook.Text = dlg.SelectedPath;
        }

        // ───────────────────────────── Results list ─────────────────────────────

        void List_RetrieveVirtualItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            // The ListView can briefly ask for a row that was just removed: give it an empty one.
            if (e.ItemIndex < 0 || e.ItemIndex >= results.Count)
            {
                e.Item = new ListViewItem(new[] { "", "", "", "" });
                return;
            }
            var r = results[e.ItemIndex];
            var it = new ListViewItem(r.Name, thumbMode ? GetThumb(r) : GetIcon(r));
            it.SubItems.Add(r.IsDir ? "" : FormatSize(r.Size));
            it.SubItems.Add(r.Modified.ToString("g"));
            it.SubItems.Add(r.Folder);
            e.Item = it;
        }

        static string FormatSize(long bytes) => $"{Math.Ceiling(bytes / 1024.0):N0} KB";

        void SortBy(int col)
        {
            if (sortCol == col) sortAsc = !sortAsc;
            else { sortCol = col; sortAsc = true; }

            var cmpStr = StringComparer.CurrentCultureIgnoreCase;
            Comparison<ResultItem> cmp = col switch
            {
                0 => (a, b) => cmpStr.Compare(a.Name, b.Name),
                1 => (a, b) => a.Size.CompareTo(b.Size),
                2 => (a, b) => a.Modified.CompareTo(b.Modified),
                _ => (a, b) =>
                {
                    int r = cmpStr.Compare(a.Folder, b.Folder);
                    return r != 0 ? r : cmpStr.Compare(a.Name, b.Name);
                },
            };
            results.Sort(sortAsc ? cmp : (a, b) => cmp(b, a));
            for (int i = 0; i < sortItems.Length; i++) sortItems[i].Checked = i == col;
            list.SelectedIndices.Clear();
            list.Invalidate();
        }

        IEnumerable<ResultItem> Selected() =>
            list.SelectedIndices.Cast<int>().Where(i => i < results.Count).Select(i => results[i]);

        void List_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.C) { CopySelected(true); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.A) { SelectAll(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { OpenSelected(); e.Handled = true; }
        }

        /// <summary>
        /// Drags the selected files/folders out as a regular file drop, so they can be dropped into
        /// Explorer, the desktop, an e-mail, an editor, etc. (Explorer decides copy/move like usual:
        /// Ctrl = copy, Shift = move, Alt = shortcut.)
        /// </summary>
        void DragSelectedOut()
        {
            var items = Selected().Where(r => r.IsDir ? Directory.Exists(r.FullPath) : File.Exists(r.FullPath)).ToList();
            if (items.Count == 0) return;

            var data = new DataObject(DataFormats.FileDrop, items.Select(r => r.FullPath).ToArray());
            var effect = list.DoDragDrop(data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            if (effect == DragDropEffects.Copy || effect == DragDropEffects.Link) return;

            // A move: remove the results that are gone. Explorer often moves *after* the drop returns
            // (and then reports None), so check now and again a few times over the next seconds.
            // The first check runs after the drag has fully unwound, not inside the ItemDrag handler.
            BeginInvoke(new Action(() => RemoveMissing(items)));
            var delays = new Queue<int>(new[] { 500, 1500, 4000 });
            var timer = new System.Windows.Forms.Timer { Interval = delays.Dequeue() };
            timer.Tick += (s, e) =>
            {
                RemoveMissing(items);
                if (delays.Count == 0 || items.Count == 0) { timer.Stop(); timer.Dispose(); }
                else timer.Interval = delays.Dequeue();
            };
            timer.Start();
        }

        /// <summary>Removes from the results those of <paramref name="candidates"/> that no longer exist on disk.</summary>
        void RemoveMissing(List<ResultItem> candidates)
        {
            var gone = new HashSet<ResultItem>(candidates.Where(r => !(r.IsDir ? Directory.Exists(r.FullPath) : File.Exists(r.FullPath))));
            if (gone.Count == 0) return;
            candidates.RemoveAll(gone.Contains);

            // Order matters in a virtual ListView: clear the selection while the old indexes are
            // still valid, then shrink the list, then repaint.
            list.SelectedIndices.Clear();
            results.RemoveAll(gone.Contains);
            list.VirtualListSize = results.Count;
            list.Invalidate();
            lblItems.Text = $"{results.Count:N0} items";
            lblStatus.Text = gone.Count == 1 ? "Moved: " + gone.First().Name : $"Moved {gone.Count} items";
        }

        void OpenSelected()
        {
            foreach (var r in Selected().Take(10)) Shell(r.FullPath);
        }

        void OpenContainingFolder()
        {
            var r = Selected().FirstOrDefault();
            if (r == null) return;
            try { Process.Start("explorer.exe", $"/select,\"{r.FullPath}\""); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        }

        void Shell(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        }

        void CopySelected(bool fullPath)
        {
            var text = string.Join("\r\n", Selected().Select(r => fullPath ? r.FullPath : r.Name));
            if (text.Length > 0) Clipboard.SetText(text);
        }

        void ExcludeSelectedFolder()
        {
            var r = Selected().FirstOrDefault();
            if (r == null) return;
            string folder = r.IsDir ? r.FullPath : r.Folder;
            var lines = txtExclude.Lines.ToList();
            if (!lines.Any(l => string.Equals(l.Trim(), folder, StringComparison.OrdinalIgnoreCase)))
            {
                lines.Add(folder);
                txtExclude.Lines = lines.Where((l, i) => l.Trim().Length > 0 || i < lines.Count - 1).ToArray();
            }
            chkExclude.Checked = true;
            lblStatus.Text = "Added to exclude list: " + folder;
        }

        void ExportCsv()
        {
            if (results.Count == 0) return;
            using var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv|Text file (*.txt)|*.txt", FileName = "search results.csv" };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
            var sb = new StringBuilder("Name,Size (bytes),Date Modified,In Folder,Full Path\r\n");
            foreach (var r in results)
                sb.Append(Q(r.Name)).Append(',').Append(r.IsDir ? "" : r.Size.ToString()).Append(',')
                  .Append(Q(r.Modified.ToString("yyyy-MM-dd HH:mm:ss"))).Append(',')
                  .Append(Q(r.Folder)).Append(',').Append(Q(r.FullPath)).Append("\r\n");
            // UTF-8 with BOM so Excel shows Hebrew names correctly.
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            lblStatus.Text = "Saved " + results.Count.ToString("N0") + " items to " + dlg.FileName;
        }

        void TogglePanel()
        {
            split.Panel1Collapsed = !split.Panel1Collapsed;
            miPanel.Checked = !split.Panel1Collapsed;
        }

        void About() =>
            MessageBox.Show(this, "FileSearch 0.1\r\nFile search in the classic Windows style,\r\nwith folder exclusion rules.",
                "About FileSearch", MessageBoxButtons.OK, MessageBoxIcon.Information);

        // ───────────────────────────── Form events ─────────────────────────────

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            split.SplitterDistance = S(272);
            split.Panel1MinSize = S(180);
            // Keep the Explorer menu in line with the setting (and fix its path if the exe moved).
            ExplorerMenu.Sync(settings.ExplorerContextMenu);
            cmbName.Select();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            cts?.Cancel();
            SaveSettingsFromUi();
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape && cts != null) { cts.Cancel(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ───────────────────────────── Win32 ─────────────────────────────

        int GetIcon(ResultItem r)
        {
            string key = r.IsDir ? "\\dir" : Path.GetExtension(r.Name);
            if (key.Length == 0) key = "\\noext";
            if (iconIndex.TryGetValue(key, out int idx)) return idx;

            string fake = r.IsDir ? "folder" : "file" + (key.StartsWith("\\") ? "" : key);
            uint attr = r.IsDir ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
            // Small and large lists are always added together, so they share the same index.
            var small = LoadShellIcon(fake, attr, SHGFI_SMALLICON);
            var large = LoadShellIcon(fake, attr, SHGFI_LARGEICON);
            idx = -1;
            if (small != null)
            {
                icons.Images.Add(small);
                iconsLarge.Images.Add(large ?? small);
                idx = icons.Images.Count - 1;
            }
            iconIndex[key] = idx;
            return idx;
        }

        static Icon LoadShellIcon(string fake, uint attr, uint sizeFlag)
        {
            var info = new SHFILEINFO();
            SHGetFileInfo(fake, attr, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON | sizeFlag | SHGFI_USEFILEATTRIBUTES);
            if (info.hIcon == IntPtr.Zero) return null;
            Icon result;
            using (var ic = Icon.FromHandle(info.hIcon)) result = (Icon)ic.Clone();
            DestroyIcon(info.hIcon);
            return result;
        }

        void SetViewMode(View mode, bool thumbs = false)
        {
            thumbMode = thumbs;
            list.BeginUpdate();
            list.View = View.Details;   // forces the icon layout to be recalculated
            list.LargeImageList = thumbs ? EnsureThumbs() : iconsLarge;
            list.View = mode;
            list.EndUpdate();
            foreach (var kv in viewItems) kv.Value.Checked = !thumbs && kv.Key == mode;
            miThumbs.Checked = thumbs;
        }

        // ───────────────────────────── Thumbnails ─────────────────────────────

        ImageList EnsureThumbs()
        {
            if (thumbList != null) return thumbList;
            thumbSize = S(96);
            thumbList = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(thumbSize, thumbSize) };
            thumbLoader = new ThumbnailLoader(thumbSize);
            thumbLoader.Loaded += (path, gen, bmp) =>
            {
                if (IsDisposed || !IsHandleCreated) { bmp?.Dispose(); return; }
                try { BeginInvoke(new Action(() => ThumbLoaded(path, gen, bmp))); }
                catch (InvalidOperationException) { bmp?.Dispose(); }
            };
            return thumbList;
        }

        void ClearThumbs()
        {
            if (thumbList == null) return;
            thumbLoader.Reset();
            thumbIndex.Clear();
            thumbPlaceholder.Clear();
            thumbList.Images.Clear();
        }

        int GetThumb(ResultItem r)
        {
            if (thumbIndex.TryGetValue(r.FullPath, out int idx)) return idx;
            thumbIndex[r.FullPath] = idx = ThumbPlaceholder(r);   // shown until the real one arrives
            thumbLoader.Request(r.FullPath);
            return idx;
        }

        /// <summary>The file type's large icon, centered on a thumbnail-sized canvas.</summary>
        int ThumbPlaceholder(ResultItem r)
        {
            int icon = GetIcon(r);
            if (thumbPlaceholder.TryGetValue(icon, out int idx)) return idx;
            var canvas = new Bitmap(thumbSize, thumbSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            if (icon >= 0)
                using (var g = Graphics.FromImage(canvas))
                {
                    var img = iconsLarge.Images[icon];
                    g.DrawImage(img, (thumbSize - img.Width) / 2, (thumbSize - img.Height) / 2, img.Width, img.Height);
                }
            thumbList.Images.Add(canvas);
            idx = thumbList.Images.Count - 1;
            thumbPlaceholder[icon] = idx;
            return idx;
        }

        void ThumbLoaded(string path, int gen, Bitmap bmp)
        {
            if (bmp == null) return;                       // keep the placeholder
            if (gen != thumbLoader.Generation) { bmp.Dispose(); return; }
            thumbList.Images.Add(bmp);
            thumbIndex[path] = thumbList.Images.Count - 1;
            if (thumbMode) list.Invalidate();
        }

        void SetBars(bool toolbar, bool status)
        {
            toolStrip.Visible = miToolbar.Checked = toolbar;
            statusStrip.Visible = miStatusBar.Checked = status;
        }

        void SelectAll()
        {
            var item = new LVITEM { mask = LVIF_STATE, state = LVIS_SELECTED, stateMask = LVIS_SELECTED };
            SendMessage(list.Handle, LVM_SETITEMSTATE, new IntPtr(-1), ref item);
        }

        const uint SHGFI_ICON = 0x100, SHGFI_SMALLICON = 0x1, SHGFI_LARGEICON = 0x0, SHGFI_USEFILEATTRIBUTES = 0x10;
        const uint FILE_ATTRIBUTE_DIRECTORY = 0x10, FILE_ATTRIBUTE_NORMAL = 0x80;
        const int LVM_SETITEMSTATE = 0x102B;
        const uint LVIF_STATE = 0x8, LVIS_SELECTED = 0x2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct LVITEM
        {
            public uint mask;
            public int iItem;
            public int iSubItem;
            public uint state;
            public uint stateMask;
            public IntPtr pszText;
            public int cchTextMax;
            public int iImage;
            public IntPtr lParam;
            public int iIndent;
            public int iGroupId;
            public uint cColumns;
            public IntPtr puColumns;
            public IntPtr piColFmt;
            public int iGroup;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref LVITEM lParam);
    }
}
