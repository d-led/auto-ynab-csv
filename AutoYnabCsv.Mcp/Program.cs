using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

const string Instructions = """
    auto-ynab-csv answers from local snapshots and bank exports; read-only tools never call the YNAB API.
    ynab_catchup is the first tool for "what is wrong and what do I do next": it names the accounts, uses each export's closing total and date, and shows the last bank and plan transaction dates.
    ynab_accounts, ynab_exports, ynab_reconcile, ynab_categorization, ynab_gaps, ynab_plan and ynab_journal are also offline.
    If the YNAB API hourly allowance is exhausted or too low for a repair, ask the human to log in to https://app.ynab.com in the built-in browser; the logged-in UI can be used as the fallback (including Playwright/browser automation) while the API is unavailable.
    Writes (ynab_update_memo, ynab_create_adjustment) need YNAB_TOKEN and an explicit apply=true after a dry-run preview; they are journaled for undo.
    """;

var builder = Host.CreateApplicationBuilder(args);

// stdout carries the protocol itself, so a log line written there would corrupt a message. Everything
// the server says about itself goes to stderr.
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

builder
    .Services.AddMcpServer(options => options.ServerInstructions = Instructions)
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
