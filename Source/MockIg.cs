using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

class MockIg : HttpMessageHandler
{
    int orders;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var path = req.RequestUri.AbsolutePath.Split("/deal/")[1];
        if (req.RequestUri.Host != "demo-api.ig.com") throw new Exception();
        object body;
        switch (path)
        {
            case "session": body = new { currentAccountId = "TEST" }; break;
            case "accounts": body = new { accounts = new[] { new { accountId = "TEST", currency = "SEK", accountType = "CFD" } } }; break;
            case "prices/TEST01":
                body = new { prices = Enumerable.Range(-201, 202).Select(i => new { snapshotTimeUTC = DateTime.UtcNow.Date.AddDays(i), closePrice = new { bid = i == -1 ? (orders == 0 ? 101 : 99) : 100 } }) }; break;
            case "positions":
                body = new { positions = orders == 1 ? new[] { new { market = new { epic = "TEST01" }, position = new { dealId = "long", size = 1, direction = "BUY" } } } : [] }; break;
            case "markets/TEST01":
                body = new { snapshot = new { marketStatus = "TRADEABLE" }, instrument = new { expiry = "-", currencies = new[] { new { code = "SEK" } } } }; break;
            case "positions/otc":
                var o = JsonNode.Parse(await req.Content.ReadAsStringAsync(ct));
                if ((string)o["direction"] != (orders == 0 ? "BUY" : "SELL") || orders == 1 && ((string)o["dealId"] != "long" || req.Headers.GetValues("_method").Single() != "DELETE")) throw new Exception();
                orders++; body = new { dealReference = "mock" }; break;
            case "confirms/mock":
                body = new { dealStatus = "ACCEPTED", level = orders == 1 ? 101 : 99, size = 1, dealId = orders == 1 ? "long" : "close", profitCurrency = "SEK", profit = -2, affectedDeals = new[] { new { dealId = "long", status = "FULLY_CLOSED" } } }; break;
            default: throw new Exception(path);
        }
        var result = new HttpResponseMessage() { Content = JsonContent.Create(body) };
        result.Headers.Add("CST", "mock"); result.Headers.Add("X-SECURITY-TOKEN", "mock");
        return result;
    }
    public static async Task Verify()
    {
        var mock = new MockIg();
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        using (var e = new Engine(false, "TEST", "TEST01", 1, mock, folder))
        {
            e.Load(); await e.Login("mock", "mock", "mock", default);
            await e.Check(default); await e.Check(default);
            if (mock.orders != 1 || e.Db.Open == null) throw new Exception("Duplicate or missing entry");
            e.Db.Checked = default;
            await e.Check(default);
        }
        using var reader = new Engine(false, "TEST", "TEST01", 1, new MockIg(), folder);
        reader.Load();
        if (mock.orders != 2 || reader.Db.Open != null || reader.Db.Profit != -2) throw new Exception("Exit or persistence failed");
    }
}
