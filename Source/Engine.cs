using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

record Bar(DateTime Day, decimal Price);
record Fill(DateTime Time, bool Buy, decimal Price, decimal Sek, decimal Percent, string Id, decimal Size);
class Ledger
{
    public List<Bar> Bars { get; set; } = [];
    public List<Fill> Trades { get; set; } = [];
    public DateTime Checked { get; set; }
    public string Pending { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Fill Open => Trades.LastOrDefault() is { Buy: true } f ? f : null;
    public decimal Average(int end, int n) => Bars.GetRange(end - n, n).Average(b => b.Price);
    public int Cross()
    {
        int n = Bars.Count;
        if (n < 201) return 0;
        decimal Gap(int i) => Average(i, 50) - Average(i, 200);
        return Gap(n) > 0 && Gap(n - 1) <= 0 ? 1 : Gap(n) < 0 && Gap(n - 1) >= 0 ? -1 : 0;
    }
    public decimal Profit => Trades.Where(t => !t.Buy && t.Time >= DateTime.UtcNow.Date.AddDays(-29)).Sum(t => t.Sek);
}
class Engine(bool live, string account, string epic, decimal size, HttpMessageHandler handler = null, string folder = null) : IDisposable
{
    readonly HttpClient http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("https://" + (live ? "api" : "demo-api") + ".ig.com/gateway/deal/"),
        Timeout = TimeSpan.FromSeconds(20)
    };
    readonly string file = Path.Combine(folder ?? AppContext.BaseDirectory, "data", (live ? "live" : "paper") + "_" + account + "_" + epic + ".json");
    FileStream lease;
    public Ledger Db;
    public void Dispose() { http.Dispose(); lease?.Dispose(); }
    public void Load()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        lease = File.Open(file + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        Db = File.Exists(file) ? JsonSerializer.Deserialize<Ledger>(File.ReadAllText(file)) : new();
        Require(Db.Pending == null, "Unresolved order. Reconcile JSON with IG before restarting.");
    }
    void Save()
    {
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(Db, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(file + ".tmp", file, true);
    }
    static void Require(bool ok, string msg) { if (!ok) throw new Exception(msg); }
    async Task<JsonNode> Call(string path, int version, CancellationToken ct, object body = null, bool close = false)
    {
        using var req = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, path);
        req.Headers.Add("Version", version.ToString());
        if (close) req.Headers.Add("_method", "DELETE");
        if (body != null) req.Content = JsonContent.Create(body);
        using var res = await http.SendAsync(req, ct);
        var j = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
        Require(res.IsSuccessStatusCode, "IG " + res.StatusCode + " " + j?["errorCode"]);
        if (path == "session") foreach (var h in new[] { "CST", "X-SECURITY-TOKEN" })
            http.DefaultRequestHeaders.Add(h, res.Headers.GetValues(h).Single());
        return j;
    }
    public async Task Login(string key, string identifier, string password, CancellationToken ct)
    {
        http.DefaultRequestHeaders.Add("X-IG-API-KEY", key);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        var s = await Call("session", 2, ct, new { identifier, password, encryptedPassword = false });
        Require((string)s["currentAccountId"] == account, "IG default account mismatch.");
        var a = await Call("accounts", 1, ct);
        Require(a["accounts"].AsArray().Any(x => (string)x["accountId"] == account && (string)x["currency"] == "SEK" && (string)x["accountType"] == "CFD"), "Requires an SEK CFD account.");
    }
    public async Task<string> Check(CancellationToken ct)
    {
        var d = Db;
        var today = DateTime.UtcNow.Date;
        int count = d.Bars.Count >= 201 && d.Bars.Last().Day >= today.AddDays(-5) ? 8 : 340;
        var data = await Call($"prices/{epic}?resolution=DAY&max={count}&pageSize=0", 3, ct);
        var bars = data["prices"].AsArray().Select(p => new Bar(DateTime.Parse((string)p["snapshotTimeUTC"], null, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal).Date, (decimal)p["closePrice"]["bid"])).ToList();
        Require(bars.Count >= 2, "Insufficient IG prices.");
        var latest = bars.Max(b => b.Day);
        // Exclude the current in-progress session, including markets opening before midnight.
        Require(latest >= today.AddDays(-1) && latest <= today, "Waiting for fresh daily prices.");
        d.Bars = d.Bars.Concat(bars).Where(b => b.Day < latest).GroupBy(b => b.Day).Select(g => g.Last()).OrderBy(b => b.Day).TakeLast(340).ToList();
        Require(d.Bars.Count >= 201 && d.Bars.Last().Day >= today.AddDays(-5), "Need 201 recent completed daily bars.");
        Save();
        var pos = (await Call("positions", 2, ct))["positions"].AsArray().Where(x => (string)x["market"]["epic"] == epic).Select(x => x["position"]).ToList();
        var entry = d.Open;
        Require(entry == null ? pos.Count == 0 : pos.Count == 1 && (string)pos[0]["dealId"] == entry.Id && (decimal)pos[0]["size"] == entry.Size && (string)pos[0]["direction"] == "BUY", "Position mismatch. Check IG and ledger.");
        var day = d.Bars.Last().Day;
        bool buy = entry == null;
        if (day <= d.Checked || d.Cross() != (buy ? 1 : -1))
        {
            d.Checked = day; Save(); return "No new actionable crossover";
        }
        var market = await Call("markets/" + epic, 3, ct);
        if ((string)market["snapshot"]["marketStatus"] != "TRADEABLE") return "Signal pending • market closed";
        var inst = market["instrument"];
        Require(inst["currencies"].AsArray().Any(x => (string)x["code"] == "SEK"), "Market does not support SEK orders.");
        ct.ThrowIfCancellationRequested();
        d.Pending = DateTime.UtcNow.ToString("O") + (buy ? " BUY" : " SELL"); Save();
        object order = buy ? new { epic, expiry = (string)inst["expiry"], direction = "BUY", size, orderType = "MARKET", currencyCode = "SEK", forceOpen = true, guaranteedStop = false, timeInForce = "FILL_OR_KILL" } :
          new { dealId = entry.Id, direction = "SELL", size = entry.Size, orderType = "MARKET", timeInForce = "FILL_OR_KILL" };
        var result = await Call("positions/otc", buy ? 2 : 1, default, order, !buy);
        string reference = (string)result["dealReference"];
        d.Pending += " " + reference; Save();
        await Task.Delay(1500);
        var c = await Call("confirms/" + Uri.EscapeDataString(reference), 1, default);
        Require((string)c["dealStatus"] == "ACCEPTED", "Check IG order • " + c["reason"]);
        decimal price = (decimal)c["level"];
        string id = (string)c["dealId"];
        Require(price > 0 && !string.IsNullOrEmpty(id) && (decimal)c["size"] == (buy ? size : entry.Size), "Verify IG fill.");
        if (!buy) Require((string)c["profitCurrency"] == "SEK" && c["affectedDeals"].AsArray().Any(x => (string)x["dealId"] == entry.Id && (string)x["status"] == "FULLY_CLOSED"), "Verify IG close and currency.");
        d.Trades.Add(new(DateTime.UtcNow, buy, price, buy ? 0 : (decimal)c["profit"], buy ? 0 : 100 * (price / entry.Price - 1), id, buy ? size : entry.Size));
        d.Checked = day; d.Pending = null; Save();
        return buy ? "Buy confirmed" : "Sell confirmed";
    }
}

