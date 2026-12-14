# Walter · IG trend following

Walter is a Windows desktop bot written in C# and .NET 10. Its single dark dashboard shows daily prices, two moving averages, trade markers, the tracked position and 30-day realized profit and loss.

**Start with IG Paper.** This software has been tested offline with simulated responses only. Live mode can place real leveraged CFD orders. There is no protective stop, position sizing model or daily loss limit. Stop leaves open positions at IG. Monitor them independently.

## Run on Windows

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run these commands from the repository root.

~~~powershell
dotnet publish Source/Walter.csproj -c Release -o App
.\App\Walter.exe
~~~

If you already have the compiled App folder, keep its files together and install the .NET 10 Desktop Runtime. Use a writable folder and keep the same data directory across upgrades. The initial chart is illustrative sample data. Its trades are hand-placed to demonstrate the display and do not represent strategy performance.

1. Leave **IG Paper** selected for the [IG demo gateway](https://labs.ig.com/rest-trading-api-guide.html). Clicking the mode button switches environments and clears inputs.
2. Enter your IG API identifier, password, API key, default account ID, instrument EPIC and positive order size in IG units. Use a dot for decimals. Use credentials for the selected environment. Never post credentials or ledgers to GitHub.
3. Use an SEK CFD account and an instrument supporting SEK, market orders, force-open and fill-or-kill. Check the contract value, size restrictions and margin in IG. The size field is not an SEK spending cap. Login uses session v2 without application-level password encryption over HTTPS. Regions requiring encrypted passwords are unsupported.
4. Press **Start** to connect and evaluate immediately. IG Live requires a second confirmation. A recent crossover can trigger an order on startup. Keep the computer awake and the application running.
5. Press **Stop** to cancel polling and prevent new submissions. Already submitted orders may complete. Check open positions in IG before shutting down. An API error or expired session stops the loop. Check the account and restart manually.

## Strategy

Trend following seeks to capture sustained price moves. A simple moving average (SMA) is the arithmetic mean of the last N daily closes. Walter uses daily bid prices and trades long only.

| Previous completed bar | Latest completed bar | Action |
| --- | --- | --- |
| SMA 50 at or below SMA 200 | SMA 50 above SMA 200 | Buy if flat (golden cross) |
| SMA 50 at or above SMA 200 | SMA 50 below SMA 200 | Sell the tracked long (death cross) |
| Any other combination | | Hold |

The bot requests up to 340 daily bars, then refreshes eight bars hourly. It excludes the newest bar as potentially incomplete and requires at least 201 completed bars. Session dates use UTC. Check that the selected market's session boundaries match this assumption. It evaluates only the latest pair and can miss signals while offline. A market order can fill away from the signal price. A crossover exit can be late, and sideways markets can cause repeated losses.

A hypothetical seven losses of 100 SEK and three wins of 400 SEK yield 500 SEK before costs. That illustrates how win size affects results. It is not a forecast or backtest.

## Reading the dashboard

- Blue marks a buy with an entry baseline of 0% and 0 SEK realized.
- Green marks a profitable sell, red a loss and gray break-even. Percent is the price move from the entry fill. SEK is the profit from the [IG confirmation](https://labs.ig.com/reference/confirms-deal-reference.html). Price return differs from return on margin.
- Dots sit on the daily bid line at the last available bar on or before the fill date. The chart shows up to 121 completed bars. Dense annotations may be hidden.
- Realized P&L sums locally recorded closes for today and the previous 29 UTC calendar days in the selected environment, account and EPIC. It excludes open P&L, earlier account history and unrelated trades. Separately posted costs such as financing may be missing. Compare against IG statements.

## JSON storage and recovery

Each environment, account and EPIC has a separate JSON file under App/data. It contains cached bars, fills, deal IDs, the last evaluated day and any pending submission. Credentials stay in memory. Treat the plaintext files as private. Use one installation and one bot per instrument. Avoid manually trading the same EPIC while it runs.

Walter checks positions against the ledger before trading and records a pending flag before submitting an [IG order](https://labs.ig.com/reference/positions-otc.html). If confirmation fails, the flag blocks further orders. Stop the app, back up the ledger and inspect IG activity, confirmations and open positions. Reconcile any missing fills and the evaluated date before clearing Pending to null. Never clear the flag or delete a ledger just to retry an uncertain order. There is no automatic account-history reconciliation.

## Offline verification

After publishing, run the following from the repository root in PowerShell.

~~~powershell
dotnet .\App\Walter.dll --test
$LASTEXITCODE
~~~

A successful run exits with code 0 and writes preview.png in the current folder. Tests exercise both crossovers, 30-day filtering, mock login, entry, duplicate prevention, exit, JSON reload and dashboard rendering. No IG credentials are needed. Test on IG demo before considering live use.
