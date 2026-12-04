// Food Split - GST bill splitter with camera / photo bill scanning (Windows OCR).
// Built with the .NET Framework 4.x C# compiler (C# 5) - see build.ps1.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.Devices.Enumeration;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;
using Windows.Media.Ocr;
using DPixelFormat = System.Drawing.Imaging.PixelFormat;
using Size = System.Drawing.Size;

namespace FoodSplit
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            // Hidden self-test: FoodSplit.exe --ocr-test <image> <output.txt>
            if (args.Length == 3 && args[0] == "--ocr-test")
            {
                RunOcrTest(args[1], args[2]);
                return;
            }
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args.Length == 1 && File.Exists(args[0]) ? args[0] : null));
        }

        static void RunOcrTest(string image, string output)
        {
            var sb = new StringBuilder();
            try
            {
                using (var bmp = ImageUtil.LoadImageFile(image))
                {
                    var result = BillReader.RecognizeAsync(bmp).GetAwaiter().GetResult();
                    string raw;
                    var items = BillReader.ParseItems(result, out raw);
                    sb.AppendLine("=== ROWS ===").AppendLine(raw).AppendLine("=== ITEMS ===");
                    foreach (var it in items)
                        sb.AppendLine(it.Name + " | " + it.Amount.ToString("0.00", CultureInfo.InvariantCulture));
                }
            }
            catch (Exception ex) { sb.AppendLine("ERROR: " + ex); }
            File.WriteAllText(output, sb.ToString());
        }
    }

    // ------------------------------------------------------------------ main window
    class MainForm : Form
    {
        static readonly string[] EveryoneWords = { "all", "everyone", "shared", "share" };

        TextBox txtName, txtItem, txtAmount;
        NumericUpDown numGst;
        DataGridView gridItems, gridSummary;
        PictureBox picBill;
        Label lblStatus, lblTotal;
        Button btnCamera, btnUpload, btnPaste, btnRawText;
        string lastRawText = "";
        bool recalculating;

        public MainForm(string startImage)
        {
            SuspendLayout();
            Text = "Food Split - GST Calculator";
            Font = new Font("Segoe UI", 10F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(1150, 720);
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            // ---- row 1: manual entry
            var entry = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 8, 8, 0), WrapContents = true };
            txtName = new TextBox { Width = 140 };
            txtItem = new TextBox { Width = 170 };
            txtAmount = new TextBox { Width = 100 };
            numGst = new NumericUpDown { Width = 70, DecimalPlaces = 2, Minimum = 0, Maximum = 100, Value = 5, Increment = 0.5M };
            var btnAdd = new Button { Text = "Add", AutoSize = true, BackColor = Color.FromArgb(46, 125, 50), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnAdd.Click += delegate { AddManual(); };
            txtAmount.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { AddManual(); e.SuppressKeyPress = true; } };
            entry.Controls.AddRange(new Control[] {
                Lbl("Name:"), txtName, Lbl("Item:"), txtItem, Lbl("Amount (without GST):"), txtAmount,
                btnAdd, Lbl("    GST %:"), numGst });
            numGst.ValueChanged += delegate { Recalculate(); };

            // ---- row 2: scanning + actions
            var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(8, 4, 8, 4) };
            btnCamera = Btn("Scan Bill (Camera)", delegate { ScanWithCamera(); });
            btnUpload = Btn("Upload Bill Photo", delegate { UploadPhoto(); });
            btnPaste = Btn("Paste Image (Ctrl+V)", delegate { PasteImage(); });
            btnRawText = Btn("View Scanned Text", delegate { ShowText("Scanned text", lastRawText); });
            btnRawText.Enabled = false;
            actions.Controls.AddRange(new Control[] {
                btnCamera, btnUpload, btnPaste, btnRawText,
                Btn("Remove Selected", delegate { RemoveSelected(); }),
                Btn("Clear All", delegate { ClearAll(); }),
                Btn("Copy Summary", delegate { CopySummary(); }) });

            var hint = new Label
            {
                Dock = DockStyle.Top, AutoSize = false, Height = 24, Padding = new Padding(12, 0, 0, 0),
                ForeColor = Color.DimGray,
                Text = "Tip: in the Person column type one name, several names (Ravi, Anu) to share an item, or \"All\" to split it among everyone."
            };

            // ---- items grid
            gridItems = MakeGrid();
            gridItems.ReadOnly = false;
            gridItems.Columns.Add(TextCol("Person", "Person", 22, false));
            gridItems.Columns.Add(TextCol("Item", "Item", 34, false));
            gridItems.Columns.Add(TextCol("Amount", "Amount (excl. GST)", 16, false, true));
            gridItems.Columns.Add(TextCol("Gst", "GST", 12, true, true));
            gridItems.Columns.Add(TextCol("Total", "Final Amount", 16, true, true));
            gridItems.CellValueChanged += delegate { Recalculate(); };
            gridItems.RowsRemoved += delegate { Recalculate(); };
            gridItems.CellValidating += GridItems_CellValidating;
            gridItems.EditingControlShowing += GridItems_EditingControlShowing;

            // ---- summary grid
            gridSummary = MakeGrid();
            gridSummary.Columns.Add(TextCol("Person", "Person", 34, true));
            gridSummary.Columns.Add(TextCol("Sub", "Amount (excl. GST)", 22, true, true));
            gridSummary.Columns.Add(TextCol("Gst", "GST", 20, true, true));
            gridSummary.Columns.Add(TextCol("Total", "Final To Pay", 24, true, true));
            gridSummary.DefaultCellStyle.Font = new Font("Segoe UI", 10.5F, FontStyle.Bold);

            lblTotal = new Label { Dock = DockStyle.Bottom, Height = 34, TextAlign = ContentAlignment.MiddleRight, Font = new Font("Segoe UI", 12F, FontStyle.Bold), Padding = new Padding(0, 0, 10, 0) };

            var left = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
            left.Panel1.Controls.Add(gridItems);
            left.Panel1.Controls.Add(Header("Bill Items"));
            left.Panel2.Controls.Add(gridSummary);
            left.Panel2.Controls.Add(Header("Split Per Person"));
            left.Panel2.Controls.Add(lblTotal);

            picBill = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.WhiteSmoke, BorderStyle = BorderStyle.FixedSingle };
            var main = new SplitContainer { Dock = DockStyle.Fill };
            main.Panel1.Controls.Add(left);
            main.Panel2.Controls.Add(picBill);
            main.Panel2.Controls.Add(Header("Bill Photo"));

            lblStatus = new Label { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.FromArgb(240, 240, 240), Padding = new Padding(8, 0, 0, 0), Text = "Ready. Add items manually, or scan / upload a bill." };

            Controls.Add(main);
            Controls.Add(hint);
            Controls.Add(actions);
            Controls.Add(entry);
            Controls.Add(lblStatus);
            ResumeLayout(true);

            Load += delegate
            {
                main.SplitterDistance = (int)(main.Width * 0.68);
                left.SplitterDistance = (int)(left.Height * 0.55);
                Recalculate();
            };
            Shown += delegate { if (startImage != null) OpenImageFile(startImage); };
            KeyDown += MainForm_KeyDown;

            // Drag & drop a bill photo onto the window
            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) OpenImageFile(files[0]);
            };
        }

        // ---------- small UI helpers
        static Label Lbl(string t) { return new Label { Text = t, AutoSize = true, Margin = new Padding(6, 7, 2, 0) }; }

        Button Btn(string t, EventHandler h)
        {
            var b = new Button { Text = t, AutoSize = true, Padding = new Padding(4, 2, 4, 2) };
            b.Click += h;
            return b;
        }

        static Label Header(string t)
        {
            return new Label { Text = t, Dock = DockStyle.Top, Height = 28, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 10.5F, FontStyle.Bold), BackColor = Color.FromArgb(232, 245, 233), Padding = new Padding(6, 0, 0, 0) };
        }

        static DataGridView MakeGrid()
        {
            var g = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White,
                ReadOnly = true, MultiSelect = true, BorderStyle = BorderStyle.None
            };
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            g.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            g.DefaultCellStyle.Padding = new Padding(2, 3, 2, 3);
            g.EnableHeadersVisualStyles = true;
            return g;
        }

        static DataGridViewTextBoxColumn TextCol(string name, string header, float weight, bool readOnly, bool numeric = false)
        {
            var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, FillWeight = weight, ReadOnly = readOnly, SortMode = DataGridViewColumnSortMode.NotSortable };
            if (numeric) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            if (readOnly) c.DefaultCellStyle.BackColor = Color.FromArgb(248, 248, 248);
            return c;
        }

        // ---------- manual entry
        void AddManual()
        {
            decimal amt;
            if (!TryParseMoney(txtAmount.Text, out amt) || amt <= 0)
            {
                MessageBox.Show(this, "Please enter a valid amount (without GST).", "Food Split", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtAmount.Focus();
                return;
            }
            if (txtName.Text.Trim().Length == 0)
            {
                MessageBox.Show(this, "Please enter the person's name (or \"All\" to share).", "Food Split", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtName.Focus();
                return;
            }
            AddRow(txtName.Text.Trim(), txtItem.Text.Trim(), amt);
            txtItem.Clear();
            txtAmount.Clear();
            txtItem.Focus();
            SetStatus("Added.");
        }

        void AddRow(string person, string item, decimal amount)
        {
            gridItems.Rows.Add(person, item, amount.ToString("0.00", CultureInfo.InvariantCulture), "", "");
            Recalculate();
        }

        void RemoveSelected()
        {
            var rows = gridItems.SelectedRows.Cast<DataGridViewRow>().ToList();
            if (rows.Count == 0 && gridItems.CurrentRow != null) rows.Add(gridItems.CurrentRow);
            foreach (var r in rows) gridItems.Rows.Remove(r);
            Recalculate();
        }

        void ClearAll()
        {
            if (gridItems.Rows.Count > 0 &&
                MessageBox.Show(this, "Clear all items?", "Food Split", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            gridItems.Rows.Clear();
            SetBill(null);
            lastRawText = "";
            btnRawText.Enabled = false;
            Recalculate();
            SetStatus("Cleared.");
        }

        void GridItems_CellValidating(object sender, DataGridViewCellValidatingEventArgs e)
        {
            if (gridItems.Columns[e.ColumnIndex].Name != "Amount") return;
            decimal d;
            string s = Convert.ToString(e.FormattedValue);
            if (s.Trim().Length > 0 && !TryParseMoney(s, out d))
            {
                MessageBox.Show(this, "Amount must be a number, e.g. 250 or 180.50", "Food Split", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                e.Cancel = true;
            }
        }

        void GridItems_EditingControlShowing(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            var tb = e.Control as TextBox;
            if (tb == null) return;
            if (gridItems.CurrentCell.OwningColumn.Name == "Person")
            {
                var src = new AutoCompleteStringCollection();
                src.AddRange(KnownPeople().Concat(new[] { "All" }).ToArray());
                tb.AutoCompleteCustomSource = src;
                tb.AutoCompleteSource = AutoCompleteSource.CustomSource;
                tb.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            }
            else
            {
                tb.AutoCompleteMode = AutoCompleteMode.None;
            }
        }

        // ---------- calculation
        static bool IsEveryone(string s) { return EveryoneWords.Contains(s.Trim().ToLowerInvariant()); }

        static IEnumerable<string> SplitNames(string cell)
        {
            return (cell ?? "").Split(new[] { ',', '&', '/', '+', ';' }, StringSplitOptions.RemoveEmptyEntries)
                               .Select(n => n.Trim()).Where(n => n.Length > 0);
        }

        List<string> KnownPeople()
        {
            var list = new List<string>();
            foreach (DataGridViewRow r in gridItems.Rows)
                foreach (var n in SplitNames(Convert.ToString(r.Cells["Person"].Value)))
                    if (!IsEveryone(n) && !list.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase)))
                        list.Add(n);
            return list;
        }

        void Recalculate()
        {
            if (recalculating) return;
            recalculating = true;
            try
            {
                decimal pct = numGst.Value;
                var people = KnownPeople();
                var subtotals = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
                var order = new List<string>();
                decimal billSub = 0;

                foreach (DataGridViewRow r in gridItems.Rows)
                {
                    decimal amt;
                    if (!TryParseMoney(Convert.ToString(r.Cells["Amount"].Value), out amt)) amt = 0;
                    decimal gst = Math.Round(amt * pct / 100M, 2);
                    r.Cells["Gst"].Value = gst.ToString("0.00", CultureInfo.InvariantCulture);
                    r.Cells["Total"].Value = (amt + gst).ToString("0.00", CultureInfo.InvariantCulture);
                    billSub += amt;

                    var names = new List<string>();
                    foreach (var n in SplitNames(Convert.ToString(r.Cells["Person"].Value)))
                    {
                        if (IsEveryone(n)) names.AddRange(people);
                        else names.Add(n);
                    }
                    names = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (names.Count == 0) names.Add("(Not assigned)");
                    r.Cells["Person"].Style.BackColor = names[0] == "(Not assigned)" ? Color.FromArgb(255, 243, 224) : Color.Empty;

                    decimal share = amt / names.Count;
                    foreach (var n in names)
                    {
                        string key = people.FirstOrDefault(p => string.Equals(p, n, StringComparison.OrdinalIgnoreCase)) ?? n;
                        if (!subtotals.ContainsKey(key)) { subtotals[key] = 0; order.Add(key); }
                        subtotals[key] += share;
                    }
                }

                gridSummary.Rows.Clear();
                foreach (var p in order)
                {
                    decimal sub = Math.Round(subtotals[p], 2);
                    decimal gst = Math.Round(sub * pct / 100M, 2);
                    int idx = gridSummary.Rows.Add(p, Money(sub), Money(gst), Money(sub + gst));
                    if (p == "(Not assigned)") gridSummary.Rows[idx].DefaultCellStyle.ForeColor = Color.DarkOrange;
                }
                decimal billGst = Math.Round(billSub * pct / 100M, 2);
                lblTotal.Text = string.Format("Bill: {0}   +   GST {1}%: {2}   =   Grand Total: {3}",
                    Money(billSub), pct.ToString("0.##", CultureInfo.InvariantCulture), Money(billGst), Money(billSub + billGst));
            }
            finally { recalculating = false; }
        }

        static string Money(decimal d) { return d.ToString("#,##0.00", CultureInfo.InvariantCulture); }

        internal static bool TryParseMoney(string s, out decimal value)
        {
            s = (s ?? "").Replace("₹", "").Replace(",", "").Replace("Rs.", "").Replace("Rs", "").Trim();
            return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }

        void CopySummary()
        {
            if (gridSummary.Rows.Count == 0) { SetStatus("Nothing to copy yet."); return; }
            var sb = new StringBuilder();
            sb.AppendLine("Food Split (GST " + numGst.Value.ToString("0.##", CultureInfo.InvariantCulture) + "%)");
            foreach (DataGridViewRow r in gridSummary.Rows)
                sb.AppendLine(r.Cells["Person"].Value + ": " + r.Cells["Total"].Value);
            sb.AppendLine(lblTotal.Text.Substring(lblTotal.Text.IndexOf("Grand Total", StringComparison.Ordinal)));
            Clipboard.SetText(sb.ToString());
            SetStatus("Summary copied to clipboard - paste it in WhatsApp / chat.");
        }

        // ---------- bill scanning
        async void ScanWithCamera()
        {
            Bitmap shot = null;
            using (var f = new CameraForm())
            {
                if (f.ShowDialog(this) == DialogResult.OK) shot = f.TakeCapturedImage();
            }
            if (shot != null) await ProcessBill(shot);
        }

        async void UploadPhoto()
        {
            string path;
            using (var dlg = new OpenFileDialog { Title = "Choose bill photo", Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff|All files|*.*" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }
            await OpenImageFileAsync(path);
        }

        async void OpenImageFile(string path) { await OpenImageFileAsync(path); }

        async Task OpenImageFileAsync(string path)
        {
            Bitmap bmp;
            try { bmp = ImageUtil.LoadImageFile(path); }
            catch (Exception ex) { MessageBox.Show(this, "Could not open the image:\n" + ex.Message, "Food Split", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            await ProcessBill(bmp);
        }

        async void PasteImage()
        {
            Bitmap bmp = null;
            try
            {
                if (Clipboard.ContainsImage())
                {
                    using (var img = Clipboard.GetImage()) bmp = new Bitmap(img);
                }
                else if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Count > 0)
                {
                    bmp = ImageUtil.LoadImageFile(Clipboard.GetFileDropList()[0]);
                }
            }
            catch (Exception ex) { MessageBox.Show(this, "Could not read clipboard image:\n" + ex.Message, "Food Split"); return; }
            if (bmp == null) { SetStatus("Clipboard has no image. Copy a bill photo first."); return; }
            await ProcessBill(bmp);
        }

        void MainForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.V && !gridItems.IsCurrentCellInEditMode && !(ActiveControl is TextBox) &&
                (Clipboard.ContainsImage() || Clipboard.ContainsFileDropList()))
            {
                e.Handled = true;
                PasteImage();
            }
        }

        async Task ProcessBill(Bitmap bmp)
        {
            SetBill(bmp);
            SetBusy(true, "Reading the bill... please wait");
            try
            {
                var result = await BillReader.RecognizeAsync(bmp);
                string raw;
                var items = BillReader.ParseItems(result, out raw);
                lastRawText = raw;
                btnRawText.Enabled = raw.Length > 0;
                foreach (var it in items)
                    gridItems.Rows.Add("", it.Name, it.Amount.ToString("0.00", CultureInfo.InvariantCulture), "", "");
                Recalculate();

                if (items.Count == 0)
                {
                    SetStatus("No item prices found on the bill. Try a clearer, straight photo, or add items manually.");
                    if (raw.Length > 0 && MessageBox.Show(this, "Could not find item prices automatically.\nDo you want to see the text that was read?", "Food Split", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        ShowText("Scanned text", raw);
                }
                else
                {
                    SetStatus("Found " + items.Count + " item(s). Check the amounts, then type a Person for each item (or \"All\").");
                    if (gridItems.Rows.Count > 0)
                        gridItems.CurrentCell = gridItems.Rows[gridItems.Rows.Count - items.Count].Cells["Person"];
                    gridItems.Focus();
                }
            }
            catch (Exception ex)
            {
                SetStatus("Scan failed.");
                MessageBox.Show(this, ex.Message, "Food Split - scan failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { SetBusy(false, null); }
        }

        void SetBill(Bitmap bmp)
        {
            var old = picBill.Image;
            picBill.Image = bmp;
            if (old != null && old != bmp) old.Dispose();
        }

        void SetBusy(bool busy, string msg)
        {
            UseWaitCursor = busy;
            btnCamera.Enabled = btnUpload.Enabled = btnPaste.Enabled = !busy;
            if (msg != null) SetStatus(msg);
        }

        void SetStatus(string s) { lblStatus.Text = s; }

        void ShowText(string title, string text)
        {
            using (var f = new Form { Text = title, Size = new Size(600, 600), StartPosition = FormStartPosition.CenterParent, Font = Font })
            {
                f.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, Text = text.Replace("\n", "\r\n"), Font = new Font("Consolas", 10F), WordWrap = false });
                f.ShowDialog(this);
            }
        }
    }

    // ------------------------------------------------------------------ camera window
    class CameraForm : Form
    {
        readonly PictureBox pic;
        readonly ComboBox cmbCams;
        readonly Button btnCapture;
        readonly Label lblInfo;
        DeviceInformationCollection devices;
        MediaCapture capture;
        MediaFrameReader reader;
        readonly object frameLock = new object();
        Bitmap latest;
        volatile bool framePending;
        bool stopped, ok;
        Bitmap captured;

        public CameraForm()
        {
            Text = "Scan Bill - Camera";
            Font = new Font("Segoe UI", 10F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(900, 700);
            StartPosition = FormStartPosition.CenterParent;

            pic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
            cmbCams = new ComboBox { Width = 260, DropDownStyle = ComboBoxStyle.DropDownList };
            btnCapture = new Button { Text = "Capture Bill", AutoSize = true, Enabled = false, BackColor = Color.FromArgb(46, 125, 50), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 11F, FontStyle.Bold) };
            var btnCancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            bar.Controls.AddRange(new Control[] { new Label { Text = "Camera:", AutoSize = true, Margin = new Padding(3, 8, 0, 0) }, cmbCams, btnCapture, btnCancel });
            lblInfo = new Label { Dock = DockStyle.Top, Height = 30, TextAlign = ContentAlignment.MiddleCenter, BackColor = Color.FromArgb(255, 248, 225), Text = "Starting camera..." };

            Controls.Add(pic);
            Controls.Add(lblInfo);
            Controls.Add(bar);
            CancelButton = btnCancel;

            btnCapture.Click += delegate { CaptureBill(); };
            cmbCams.SelectedIndexChanged += async delegate
            {
                if (devices != null && cmbCams.SelectedIndex >= 0) await StartCameraAsync(devices[cmbCams.SelectedIndex]);
            };
            KeyPreview = true;
            KeyDown += (s, e) => { if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && btnCapture.Enabled) { CaptureBill(); e.Handled = true; } };
        }

        public Bitmap TakeCapturedImage() { var b = captured; captured = null; return b; }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
                if (devices.Count == 0) { lblInfo.Text = "No camera found. Use 'Upload Bill Photo' instead."; return; }
                int front = 0;
                for (int i = 0; i < devices.Count; i++)
                {
                    var loc = devices[i].EnclosureLocation;
                    if (loc != null && loc.Panel == Windows.Devices.Enumeration.Panel.Front) { front = i; break; }
                }
                foreach (var d in devices) cmbCams.Items.Add(d.Name);
                cmbCams.SelectedIndex = front; // starts the camera
            }
            catch (Exception ex) { lblInfo.Text = "Camera error: " + ex.Message; }
        }

        async Task StartCameraAsync(DeviceInformation dev)
        {
            btnCapture.Enabled = false;
            lblInfo.Text = "Starting " + dev.Name + "...";
            await StopCameraAsync();
            stopped = false;
            try
            {
                capture = new MediaCapture();
                await capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    VideoDeviceId = dev.Id,
                    StreamingCaptureMode = StreamingCaptureMode.Video,
                    MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                    SharingMode = MediaCaptureSharingMode.ExclusiveControl
                });

                MediaFrameSource source = null;
                foreach (var s in capture.FrameSources.Values)
                {
                    if (s.Info.SourceKind != MediaFrameSourceKind.Color) continue;
                    if (source == null || s.Info.MediaStreamType == MediaStreamType.VideoRecord) source = s;
                }
                if (source == null) throw new InvalidOperationException("This camera has no colour video stream.");

                // Prefer the highest resolution that still gives a smooth preview (>= 10 fps).
                var formats = source.SupportedFormats.Where(f => f.VideoFormat != null)
                    .OrderByDescending(f => (long)f.VideoFormat.Width * f.VideoFormat.Height).ToList();
                var best = formats.FirstOrDefault(f => f.FrameRate != null && f.FrameRate.Denominator > 0 && f.FrameRate.Numerator / (double)f.FrameRate.Denominator >= 10)
                           ?? formats.FirstOrDefault();
                if (best != null) { try { await source.SetFormatAsync(best); } catch { } }

                reader = await capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
                reader.FrameArrived += Reader_FrameArrived;
                var status = await reader.StartAsync();
                if (status != MediaFrameReaderStartStatus.Success)
                    throw new InvalidOperationException("Camera could not start (" + status + "). Close other apps using the camera.");

                lblInfo.Text = "Hold the bill steady and close, with good light. Press Capture (or Space).";
                btnCapture.Enabled = true;
            }
            catch (UnauthorizedAccessException)
            {
                lblInfo.Text = "Camera access denied. Turn on: Settings > Privacy & security > Camera > Let desktop apps access your camera.";
            }
            catch (Exception ex)
            {
                lblInfo.Text = "Camera error: " + ex.Message;
            }
        }

        void Reader_FrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
        {
            if (framePending || stopped) return;
            Bitmap bmp = null;
            try
            {
                using (var frame = sender.TryAcquireLatestFrame())
                {
                    if (frame == null || frame.VideoMediaFrame == null || frame.VideoMediaFrame.SoftwareBitmap == null) return;
                    bmp = ImageUtil.FromSoftwareBitmap(frame.VideoMediaFrame.SoftwareBitmap);
                }
            }
            catch { return; }
            if (bmp == null) return;

            framePending = true;
            try
            {
                BeginInvoke((Action)(() =>
                {
                    framePending = false;
                    if (stopped || IsDisposed) { bmp.Dispose(); return; }
                    var oldShown = pic.Image;
                    pic.Image = bmp;
                    lock (frameLock) latest = bmp;
                    if (oldShown != null) oldShown.Dispose();
                }));
            }
            catch { framePending = false; bmp.Dispose(); }
        }

        void CaptureBill()
        {
            lock (frameLock)
            {
                if (latest == null) return;
                captured = (Bitmap)latest.Clone();
            }
            ok = true;
            DialogResult = DialogResult.OK;
        }

        async Task StopCameraAsync()
        {
            stopped = true;
            if (reader != null)
            {
                reader.FrameArrived -= Reader_FrameArrived;
                try { await reader.StopAsync(); } catch { }
                reader.Dispose();
                reader = null;
            }
            if (capture != null) { capture.Dispose(); capture = null; }
        }

        bool closingDone;
        protected override async void OnFormClosing(FormClosingEventArgs e)
        {
            if (closingDone) { base.OnFormClosing(e); return; }
            e.Cancel = true;
            await StopCameraAsync();
            closingDone = true;
            DialogResult = ok ? DialogResult.OK : DialogResult.Cancel;
            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && pic.Image != null) { pic.Image.Dispose(); pic.Image = null; }
            base.Dispose(disposing);
        }
    }

    // ------------------------------------------------------------------ WinRT async -> await bridge
    // (replaces System.Runtime.WindowsRuntime, which needs the Windows SDK's Windows.winmd)
    static class WinRtAwait
    {
        public static System.Runtime.CompilerServices.TaskAwaiter<T> GetAwaiter<T>(this IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            op.Completed = (o, status) =>
            {
                try
                {
                    if (status == AsyncStatus.Completed) tcs.TrySetResult(o.GetResults());
                    else if (status == AsyncStatus.Canceled) tcs.TrySetCanceled();
                    else tcs.TrySetException(o.ErrorCode ?? new Exception("Operation failed"));
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            };
            return tcs.Task.GetAwaiter();
        }

        public static System.Runtime.CompilerServices.TaskAwaiter GetAwaiter(this IAsyncAction op)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            op.Completed = (o, status) =>
            {
                try
                {
                    if (status == AsyncStatus.Completed) { o.GetResults(); tcs.TrySetResult(true); }
                    else if (status == AsyncStatus.Canceled) tcs.TrySetCanceled();
                    else tcs.TrySetException(o.ErrorCode ?? new Exception("Operation failed"));
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            };
            return ((Task)tcs.Task).GetAwaiter();
        }
    }

    // ------------------------------------------------------------------ image helpers
    static class ImageUtil
    {
        public static Bitmap LoadImageFile(string path)
        {
            using (var fs = File.OpenRead(path))
            using (var img = Image.FromStream(fs))
            {
                var bmp = new Bitmap(img);
                const int OrientationId = 0x0112;
                if (img.PropertyIdList.Contains(OrientationId))
                {
                    int o = img.GetPropertyItem(OrientationId).Value[0];
                    RotateFlipType rf = RotateFlipType.RotateNoneFlipNone;
                    switch (o)
                    {
                        case 2: rf = RotateFlipType.RotateNoneFlipX; break;
                        case 3: rf = RotateFlipType.Rotate180FlipNone; break;
                        case 4: rf = RotateFlipType.Rotate180FlipX; break;
                        case 5: rf = RotateFlipType.Rotate90FlipX; break;
                        case 6: rf = RotateFlipType.Rotate90FlipNone; break;
                        case 7: rf = RotateFlipType.Rotate270FlipX; break;
                        case 8: rf = RotateFlipType.Rotate270FlipNone; break;
                    }
                    if (rf != RotateFlipType.RotateNoneFlipNone) bmp.RotateFlip(rf);
                }
                return bmp;
            }
        }

        public static Bitmap FromSoftwareBitmap(SoftwareBitmap sb)
        {
            SoftwareBitmap conv = sb;
            bool owned = false;
            if (sb.BitmapPixelFormat != BitmapPixelFormat.Bgra8)
            {
                conv = SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                owned = true;
            }
            try
            {
                int w = conv.PixelWidth, h = conv.PixelHeight;
                uint size = (uint)(w * h * 4);
                var buf = new Windows.Storage.Streams.Buffer(size);
                conv.CopyToBuffer(buf);
                if (buf.Length < size) buf.Length = size;
                var bytes = new byte[size];
                using (var dr = DataReader.FromBuffer(buf)) dr.ReadBytes(bytes);
                var bmp = new Bitmap(w, h, DPixelFormat.Format32bppRgb);
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, DPixelFormat.Format32bppRgb);
                for (int y = 0; y < h; y++)
                    Marshal.Copy(bytes, y * w * 4, IntPtr.Add(data.Scan0, y * data.Stride), w * 4);
                bmp.UnlockBits(data);
                return bmp;
            }
            finally { if (owned) conv.Dispose(); }
        }

        public static SoftwareBitmap ToSoftwareBitmap(Bitmap src)
        {
            int w = src.Width, h = src.Height;
            var bytes = new byte[w * h * 4];
            var data = src.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, DPixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++)
                Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), bytes, y * w * 4, w * 4);
            src.UnlockBits(data);
            for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255; // opaque
            IBuffer buf;
            using (var dw = new DataWriter()) { dw.WriteBytes(bytes); buf = dw.DetachBuffer(); }
            return SoftwareBitmap.CreateCopyFromBuffer(buf, BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
        }

        /// Scale to a size the OCR engine handles well (small images are upscaled, huge ones reduced).
        public static Bitmap PrepareForOcr(Bitmap src, int maxDim)
        {
            int longSide = Math.Max(src.Width, src.Height);
            double scale = 1.0;
            if (longSide < 1600) scale = Math.Min(2.5, 1600.0 / longSide);
            if (longSide * scale > maxDim) scale = maxDim / (double)longSide;
            int w = Math.Max(1, (int)(src.Width * scale)), h = Math.Max(1, (int)(src.Height * scale));
            var dst = new Bitmap(w, h, DPixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, w, h));
            }
            return dst;
        }
    }

    // ------------------------------------------------------------------ OCR + bill parsing
    class BillItem
    {
        public string Name;
        public decimal Amount;
    }

    static class BillReader
    {
        static readonly string[] SkipWords = {
            "total", "subtotal", "sub-total", "gst", "cgst", "sgst", "igst", "utgst", "vat", "tax", "cess", "service",
            "charge", "discount", "disc", "round", "r/off", "roundoff", "net", "cash", "card", "upi", "paytm", "gpay",
            "change", "paid", "balance", "bill", "invoice", "inv", "table", "tbl", "date", "time", "gstin", "fssai",
            "phone", "ph", "tel", "mob", "mobile", "thank", "thanks", "visit", "qty", "rate", "price", "particulars",
            "description", "tip", "savings", "saved", "payable", "grand", "amount", "amt", "kot", "order", "token",
            "cashier", "waiter", "steward", "guest", "pax", "covers", "no.", "items", "tendered", "received", "due"
        };
        static readonly HashSet<string> NoiseTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "x", "rs", "rs.", "inr", "₹", "@", "-", ":", "|", "*", "nos", "pcs" };
        static readonly Regex AmountRx = new Regex(@"^(?:₹|rs\.?)?(\d{1,3}(?:,\d{3})+|\d+)(\.\d{1,2})?/?-?$", RegexOptions.IgnoreCase);

        public static async Task<OcrResult> RecognizeAsync(Bitmap bmp)
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null) engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
            if (engine == null)
                throw new InvalidOperationException("Windows text recognition (OCR) is not available.\nInstall the English language pack: Settings > Time & language > Language & region.");

            using (var prepared = ImageUtil.PrepareForOcr(bmp, (int)OcrEngine.MaxImageDimension))
            using (var sb = ImageUtil.ToSoftwareBitmap(prepared))
            {
                return await engine.RecognizeAsync(sb);
            }
        }

        class W { public string Text; public double X, Y, H; }

        /// Groups OCR words into visual rows (receipts put the name and price far apart on one line),
        /// then pulls "item name ... price" pairs out of each row.
        public static List<BillItem> ParseItems(OcrResult result, out string rawRows)
        {
            double angle = result.TextAngle.HasValue ? result.TextAngle.Value * Math.PI / 180.0 : 0;
            double cos = Math.Cos(angle), sin = Math.Sin(angle);

            var words = new List<W>();
            foreach (var line in result.Lines)
                foreach (var word in line.Words)
                {
                    var r = word.BoundingRect;
                    double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
                    words.Add(new W { Text = word.Text, X = cx * cos + cy * sin, Y = -cx * sin + cy * cos, H = r.Height });
                }

            var rowsText = new List<string>();
            var items = new List<BillItem>();
            if (words.Count == 0) { rawRows = ""; return items; }

            double medianH = words.Select(w => w.H).OrderBy(h => h).ElementAt(words.Count / 2);
            double tol = Math.Max(4, medianH * 0.6);

            var rows = new List<List<W>>();
            var rowY = new List<double>();
            foreach (var w in words.OrderBy(w => w.Y))
            {
                int best = -1; double bestD = double.MaxValue;
                for (int i = Math.Max(0, rows.Count - 4); i < rows.Count; i++)
                {
                    double d = Math.Abs(rowY[i] - w.Y);
                    if (d < tol && d < bestD) { best = i; bestD = d; }
                }
                if (best < 0) { rows.Add(new List<W> { w }); rowY.Add(w.Y); }
                else
                {
                    rows[best].Add(w);
                    rowY[best] = rows[best].Average(x => x.Y);
                }
            }

            foreach (var row in rows)
            {
                string text = string.Join(" ", row.OrderBy(w => w.X).Select(w => w.Text));
                rowsText.Add(text);
                var item = ParseRow(text);
                if (item != null) items.Add(item);
            }
            rawRows = string.Join("\n", rowsText);
            return items;
        }

        internal static BillItem ParseRow(string text)
        {
            // Fix OCR letter/digit mix-ups inside numbers, then join prices split by OCR:
            // "180 . 00" / "180. 00" / "180 ,00" -> "180.00"
            var raw = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < raw.Length; i++) raw[i] = NormalizeToken(raw[i], i > 0 ? raw[i - 1] : null);
            text = Regex.Replace(string.Join(" ", raw), @"(\d)\s*[.,]\s*(\d{2})(?!\d)", "$1.$2");
            var tokens = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();

            int amountIdx = -1; decimal amount = 0;
            for (int i = tokens.Count - 1; i >= 0; i--)
            {
                var m = AmountRx.Match(tokens[i]);
                if (!m.Success) continue;
                decimal v;
                if (!MainForm.TryParseMoney(m.Groups[1].Value + m.Groups[2].Value, out v)) continue;
                bool hasDecimals = m.Groups[2].Success;
                if (v <= 0 || (!hasDecimals && v > 99999)) return null; // phone / bill numbers
                amountIdx = i; amount = v;
                break;
            }
            if (amountIdx < 0) return null;

            var nameParts = new List<string>();
            for (int i = 0; i < tokens.Count; i++)
            {
                if (i == amountIdx) continue;
                string t = tokens[i];
                if (NoiseTokens.Contains(t)) continue;
                if (!t.Any(char.IsLetter)) continue;          // qty, rate, serial no.
                if (Regex.IsMatch(t, @"^[\dOoeEIlSsBZ]{1,5}[.,][\dOoeEIlSsBZ]{2}$")) continue; // garbled price, e.g. "se.ee"
                if (Regex.IsMatch(t, @"^([xX]\d+|\d+[xX])$")) continue;                        // qty like x2 / 2x
                nameParts.Add(t.Trim('.', ':', '-', '|', '*'));
            }
            string name = string.Join(" ", nameParts.Where(p => p.Length > 0)).Trim();
            if (name.Count(char.IsLetter) < 2) return null;

            string lower = " " + Regex.Replace(name.ToLowerInvariant(), @"[^a-z0-9/.\-]+", " ") + " ";
            foreach (var sw in SkipWords)
                if (lower.Contains(" " + sw + " ") || lower.Contains(" " + sw + ".") || lower.Contains(" " + sw + ":"))
                    return null;
            if (Regex.IsMatch(lower, @"\b(sub ?total|cgst|sgst|gst)")) return null;

            return new BillItem { Name = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(name.ToLowerInvariant()), Amount = amount };
        }

        static string NormalizeToken(string t, string prev)
        {
            // OCR often reads 0 as O/o/e (dotted or slashed zeros), 1 as l/I, 5 as S - e.g. "18O.OO", "28e.ee"
            int digits = t.Count(char.IsDigit), letters = t.Count(char.IsLetter);
            bool numberLike = digits > 0 && Regex.IsMatch(t, @"^[₹]?[\dOoeEIlSs.,]+/?-?$")
                              && (t.IndexOfAny(new[] { '.', ',' }) >= 0 || digits >= letters);
            // the decimals of a split price: "280. ee" -> "ee"
            bool decimalPart = Regex.IsMatch(t, @"^[.,]?[OoeE\d]{2}$") && prev != null && Regex.IsMatch(prev, @"^\d[\d,]*[.,]?$")
                               && (t.StartsWith(".") || t.StartsWith(",") || prev.EndsWith(".") || prev.EndsWith(","));
            if (numberLike || decimalPart)
                t = Regex.Replace(t, "[OoeE]", "0").Replace('I', '1').Replace('l', '1').Replace('S', '5').Replace('s', '5');
            return t;
        }
    }
}
