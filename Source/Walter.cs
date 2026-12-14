using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using System.Globalization;
class Walter : Form
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var window = new Walter();
        if (args.Contains("--test"))
        {
            Task.Run(MockIg.Verify).GetAwaiter().GetResult(); var test = new Ledger();
            for (int i = 0; i < 200; i++) test.Bars.Add(new(DateTime.Today.AddDays(i - 200), 100));
            test.Bars.Add(new(DateTime.Today, 101));
            if (test.Cross() != 1) throw new Exception();
            test.Bars[200] = new(DateTime.Today, 99);
            if (test.Cross() != -1 || window.db.Profit != 500) throw new Exception();
            window.Opacity = 0; window.Show(); Application.DoEvents(); using var b = new Bitmap(window.Width, window.Height);
            window.DrawToBitmap(b, window.Bounds with { X = 0, Y = 0 }); b.Save("preview.png");
            return;
        }
        Application.Run(window);
    }
    static Color C(string hex) => ColorTranslator.FromHtml("#" + hex);
    const string white = "E9EFF8", gray = "97A8BF", blue = "55A4FF", green = "47DAB1", red = "FF7185", panel = "131F30";
    Button mode = new(), start = new(), stop = new();
    TextBox[] fields = Enumerable.Range(0, 6).Select(i => new TextBox { UseSystemPasswordChar = i == 1 || i == 2, BorderStyle = BorderStyle.None, ForeColor = C(white), BackColor = C("203046") }).ToArray();
    bool live, sample = true;
    CancellationTokenSource run;
    Ledger db = new();
    string status = "Enter IG details below to replace the illustrated data.";
    public Walter()
    {
        Text = "Walter   /   IG Trend Following"; BackColor = C("0B1320"); DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None; MinimumSize = new(860, 550); ClientSize = new(1200, 740);
        StartPosition = FormStartPosition.CenterScreen;
        foreach (var b in new[] { mode, start, stop })
        {
            b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.ForeColor = C(white);
            b.BackColor = C("253750"); b.Cursor = Cursors.Hand; Controls.Add(b);
        }
        start.BackColor = C("215ED2"); start.Text = "▶   Start"; stop.Text = "■   Stop"; stop.Enabled = false;
        mode.Text = "IG Paper   ⇄";
        mode.Click += (_, _) =>
        {
            live = !live; mode.Text = live ? "IG Live   ⇄" : "IG Paper   ⇄"; mode.BackColor = C(live ? "AB334B" : "253750");
            foreach (var f in fields) f.Clear();
            sample = false; db = new(); status = "Enter credentials for the selected environment."; Invalidate();
        };
        start.Click += async (_, _) => await Run();
        stop.Click += (_, _) => { run?.Cancel(); status = "Stopping • settling any submitted order"; Invalidate(); };
        FormClosing += (_, e) => { if (run != null) { e.Cancel = true; stop.PerformClick(); } };
        Controls.AddRange(fields);
        var rand = new Random(71); double noise = 0;
        for (int i = 0; i < 340; i++)
        {
            noise = .8 * noise + rand.NextDouble() * 4 - 2;
            db.Bars.Add(new(DateTime.UtcNow.Date.AddDays(i - 340), (decimal)(116 + i * .05 + 6 * Math.Sin(i * .092) + 2 * Math.Sin(i * .23) + noise)));
        }
        foreach (var (i, buy, p) in new[] { (238, true, 0), (265, false, -355), (319, true, 0), (332, false, 500) })
        {
            var b = db.Bars[i]; db.Trades.Add(new(b.Day, buy, b.Price, p, buy ? 0 : 100 * (b.Price / db.Open.Price - 1), "sample", 1));
        }
        Resize += (_, _) => Fit(); Fit();
    }
    void Fit()
    {
        float s = Math.Min(ClientSize.Width / 1200f, ClientSize.Height / 740f);
        void Place(Control c, int x, int y, int w, int h)
        {
            c.SetBounds((int)(x * ClientSize.Width / 1200f), (int)(y * ClientSize.Height / 740f), (int)(w * ClientSize.Width / 1200f), (int)(h * ClientSize.Height / 740f));
            c.Font = new Font("Segoe UI", 15 * s, FontStyle.Bold, GraphicsUnit.Pixel);
        }
        Place(mode, 756, 24, 148, 42); Place(start, 919, 24, 122, 42); Place(stop, 1054, 24, 114, 42);
        for (int i = 0; i < 6; i++) Place(fields[i], 47 + 187 * i, 677, 160, 29);
        Invalidate();
    }
    async Task Run()
    {
        string[] a = fields.Select(f => f.Text.Trim()).ToArray();
        if (a.Any(string.IsNullOrEmpty) || !Regex.IsMatch(a[3], @"^[A-Za-z0-9]{1,30}$") || !Regex.IsMatch(a[4], @"^[A-Za-z0-9._]{6,30}$") || !decimal.TryParse(a[5], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var size) || size <= 0)
        {
            status = "Complete all fields. Use a valid EPIC and positive size with a decimal point."; Invalidate(); return;
        }
        if (live && MessageBox.Show($"Real money • {a[3]}\n{a[4]} • size {size}\nAutomated market orders without a protective stop. Losses are possible. Stop leaves positions open.\nStart live trading?", "Confirm IG Live", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        run = new(); var ct = run.Token;
        start.Enabled = mode.Enabled = false; stop.Enabled = true; foreach (var f in fields) f.ReadOnly = true;
        sample = false; db = new(); status = "Connecting to IG…"; Invalidate();
        using var ig = new Engine(live, a[3], a[4], size);
        try
        {
            ig.Load(); db = ig.Db; await ig.Login(a[2], a[0], fields[1].Text, ct);
            while (true)
            {
                status = await ig.Check(ct) + "   /   Checked " + DateTime.Now.ToString("HH:mm") + " local   /   Hourly";
                Invalidate(); await Task.Delay(TimeSpan.FromHours(1), ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { status = "Stopped • positions remain open"; }
        catch (Exception e) { status = "Stopped • " + (ig.Db?.Pending != null ? "Check unresolved order with IG • " : "") + e.Message; }
        finally
        {
            run.Dispose(); run = null; start.Enabled = mode.Enabled = true; stop.Enabled = false;
            foreach (var f in fields) f.ReadOnly = false; Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.ScaleTransform(ClientSize.Width / 1200f, ClientSize.Height / 740f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        void Box(float x, float y, float w, float h, string color)
        {
            using var b = new SolidBrush(C(color)); g.FillRectangle(b, x, y, w, h);
        }
        void Label(string t, float x, float y, float sz = 15, string color = white, bool bold = false, float width = 1150)
        {
            using var f = new Font("Segoe UI", sz, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            using var b = new SolidBrush(C(color));
            using var fmt = new StringFormat { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
            g.DrawString(t, f, b, new RectangleF(x, y, width, sz * 1.7f), fmt);
        }
        for (int i = 0; i < 3; i++) Box(33 + 10 * i, 44 - i * 7, 6, 16 + i * 7, blue);
        Label("Walter", 73, 22, 30, white, true); Label("TREND FOLLOWING    /    DAILY", 202, 36, 14, gray, true);
        Label(sample ? "●   SAMPLE DATA" : run == null ? "●   STOPPED" : "●   ACTIVE", 560, 35, 15, sample ? "F6C573" : run == null ? gray : green, true);
        string Signed(decimal n) => n.ToString("+#,0.##;-#,0.##;0");
        var bars = db.Bars; int n = bars.Count;
        string Avg(int k) => n < k ? "—" : db.Average(n, k).ToString("N2");
        void Card(int i, string title, string value, string color)
        {
            int x = 32 + 287 * i; Box(x, 91, 275, 96, panel); Label(title, x + 18, 105, 14, gray, true);
            Label(value, x + 17, 129, 26, color, true, 245);
        }
        Card(0, "REALIZED P&L    /    30 DAYS", Signed(db.Profit) + " SEK", db.Profit == 0 ? white : db.Profit > 0 ? green : red);
        Card(1, "POSITION", db.Open == null ? "Flat" : "Long  ×  " + db.Open.Size, white);
        Card(2, "SMA    /    50 DAYS", Avg(50), "54CFDC"); Card(3, "SMA    /    200 DAYS", Avg(200), "FCBE69");
        Box(32, 203, 1136, 364, panel);
        Label(sample ? "Illustrative price history" : fields[4].Text + "    /    Daily bid", 51, 218, 19, white, true, 510);
        Label("●  Buy", 643, 221, 15, blue, true); Label("●  Winning sell", 740, 221, 15, green, true); Label("●  Losing sell", 896, 221, 15, red, true);
        Label("1D", 1107, 221, 15, gray, true);
        if (n >= 201)
        {
            int first = Math.Max(199, n - 121);
            var series = new[] { 1, 50, 200 }.Select(k => Enumerable.Range(first, n - first).Select(i => (float)db.Average(i + 1, k)).ToArray()).ToArray();
            float lo = series.Min(a => a.Min()), hi = series.Max(a => a.Max());
            float X(int i) => 62 + 997f * i / (n - first - 1);
            float Y(float v) => 483 - 177 * (v - lo) / Math.Max(.000001f, hi - lo);
            for (int i = 0; i < 5; i++)
            {
                Box(60, 306 + 44 * i, 1005, 1, "263447"); Label((hi - i * (hi - lo) / 4).ToString("0.##"), 1078, 296 + 44 * i, 13, gray);
                int j = i * (n - first - 1) / 4; Label(bars[first + j].Day.ToString("dd MMM"), X(j) - 12, 533, 14, gray);
            }
            for (int k = 0; k < 3; k++)
            {
                using var pen = new Pen(C(new[] { "CADBF9", "54CFDC", "FCBE69" }[k]), k == 0 ? 2.6f : 2);
                g.DrawLines(pen, series[k].Select((v, i) => new PointF(X(i), Y(v))).ToArray());
            }
            var used = new List<RectangleF>();
            foreach (var t in db.Trades.Where(t => t.Time.Date >= bars[first].Day).Reverse())
            {
                int j = bars.FindLastIndex(b => b.Day <= t.Time.Date) - first;
                float x = X(j), y = Y(series[0][j]);
                string col = t.Buy ? blue : t.Sek > 0 ? green : t.Sek < 0 ? red : gray;
                using var brush = new SolidBrush(C(col)); g.FillEllipse(brush, x - 6, y - 6, 12, 12);
                float left = Math.Clamp(x - 95, 46, 963);
                foreach (float top in new[] { t.Buy ? y + 12 : y - 38, 255, 503, 280, 478 })
                {
                    var r = new RectangleF(left, top, 194, 25);
                    if (used.Any(u => u.IntersectsWith(r))) continue;
                    used.Add(r); Box(left, top, 194, 25, "0B1524");
                    Label(Signed(t.Percent) + "%   /   " + Signed(t.Sek) + " SEK", left + 7, top + 3, 14, col, true, 184); break;
                }
            }
        }
        else Label("Start to load daily prices from IG", 443, 362, 20, gray);
        Label(status, 33, 583, 16, white, false, 1130);
        Box(32, 625, 1136, 91, panel);
        string[] names = { "IG username", "Password", "API key", "Account ID", "Market EPIC", "Order size" };
        for (int i = 0; i < 6; i++)
        {
            Label(names[i], 45 + i * 187, 638, 14, gray, true);
            Box(42 + i * 187, 670, 172, 34, "203046");
        }
    }
}


