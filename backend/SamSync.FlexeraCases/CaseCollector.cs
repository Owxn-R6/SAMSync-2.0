using System.Text.RegularExpressions;
using Microsoft.Playwright;
using SamSyncOrbit.Connectors.Adapters;

namespace SamSync.FlexeraCases;

public sealed record CollectResult(bool Succeeded, string Message, IReadOnlyList<string> AuraBodies);

/// <summary>
/// Signs in to the Flexera Community with a headless Chromium and collects the JSON the case list page loads
/// (/s/sfsites/aura responses). It reads the site's own data rather than the page's layout, which changes more often.
/// It never types the password anywhere but an https page on one of the sign-in hosts.
/// </summary>
public sealed partial class CaseCollector(
    JobSettings settings,
    string? executablePath = null,
    Func<IBrowserContext, Task>? configureContext = null)
{
    private const string RefusedMessage = "Sign-in to the Flexera Community was refused or didn't finish. Check the username and password.";
    private const int MaxBodies = 400;
    private const long MaxTotalChars = 50_000_000;

    public async Task<CollectResult> CollectAsync(CancellationToken ct)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, ExecutablePath = executablePath });
        await using var context = await browser.NewContextAsync(new()
        {
            Locale = "en-GB",
            ViewportSize = new() { Width = 1440, Height = 1000 },
        });
        if (configureContext is not null)
        {
            await configureContext(context); // tests only: serve a fake site
        }
        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(60_000);

        var bodies = new List<string>();
        long total = 0;
        var pending = new List<Task>();
        var gate = new object();

        page.Response += (_, response) =>
        {
            if (!settings.IsSignInHost(response.Url) || !response.Url.Contains("/sfsites/aura", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var read = Task.Run(async () =>
            {
                try
                {
                    var text = await response.TextAsync();
                    lock (gate)
                    {
                        if (bodies.Count < MaxBodies && total + text.Length <= MaxTotalChars)
                        {
                            bodies.Add(text);
                            total += text.Length;
                        }
                    }
                }
                catch (PlaywrightException)
                {
                    // The page moved on before the body could be read; the next response will do.
                }
            }, ct);
            lock (gate) pending.Add(read);
        };

        try
        {
            await page.GotoAsync(settings.CasesUrl.ToString(), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

            if (IsLoginPage(page.Url))
            {
                var signIn = await SignInAsync(page, ct);
                if (signIn is not null)
                {
                    await SaveDebugAsync(page, "sign-in");
                    return new CollectResult(false, signIn, []);
                }

                if (!page.Url.StartsWith(settings.CasesUrl.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    await page.GotoAsync(settings.CasesUrl.ToString(), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                }
                await page.WaitForLoadStateAsync(LoadState.NetworkIdle);

                // Sign-in passes through in-between pages; only landing on the case list counts.
                if (IsLoginPage(page.Url))
                {
                    await SaveDebugAsync(page, "sign-in");
                    return new CollectResult(false, RefusedMessage, []);
                }
            }

            async Task<(string Warning, List<string> Bodies)> ReadViewAsync()
            {
                var warning = await ChooseViewAsync(page);
                await ShowMostEntriesAsync(page);
                await LoadMoreRowsAsync(page, () => { lock (gate) return bodies.Count; }, ct);

                Task[] waits;
                lock (gate) waits = pending.ToArray();
                await Task.WhenAll(waits);
                lock (gate) return (warning, bodies.ToList());
            }

            var view = await ReadViewAsync();
            if (!FlexeraCaseExtractor.Extract(view.Bodies).SawCaseData)
            {
                // The list now and then loads without its data; one more go usually gets it.
                Console.Error.WriteLine("The case list sent no case data; loading it once more.");
                await page.GotoAsync(settings.CasesUrl.ToString(), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
                view = await ReadViewAsync();
            }

            return new CollectResult(true, $"Collected {view.Bodies.Count} response(s) from the case list.{view.Warning}", view.Bodies);
        }
        catch (TimeoutException ex)
        {
            await SaveDebugAsync(page, "timeout");
            return new CollectResult(false, settings.Scrub($"The Flexera Community page timed out: {ex.Message}"), []);
        }
        catch (PlaywrightException ex)
        {
            await SaveDebugAsync(page, "error");
            return new CollectResult(false, settings.Scrub($"The browser failed: {ex.Message}"), []);
        }
    }

    internal static bool IsLoginPage(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && LoginPathRegex().IsMatch(u.AbsolutePath);

    /// <summary>Returns null when signed in, otherwise why not (with no sign-in details in it).</summary>
    private async Task<string?> SignInAsync(IPage page, CancellationToken ct)
    {
        if (!settings.IsSignInHost(page.Url))
        {
            return $"The sign-in page is on an unexpected host ({new Uri(page.Url).Host}), so the password was not typed.";
        }

        var user = page.GetByLabel("Username", new() { Exact = false }).Or(page.Locator("input[type=email], input[name*=user i]")).First;
        var pass = page.GetByLabel("Password", new() { Exact = false }).Or(page.Locator("input[type=password]")).First;
        await user.FillAsync(settings.Username);
        await pass.FillAsync(settings.Password);

        // Check once more, just before the password goes out, that the page hasn't moved somewhere else.
        if (!settings.IsSignInHost(page.Url))
        {
            return "The sign-in page moved to another host before submitting, so the password was not sent.";
        }

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in", Exact = false }).First.ClickAsync();

        try
        {
            await page.WaitForURLAsync(url => !IsLoginPage(url), new() { Timeout = 60_000 });
        }
        catch (TimeoutException)
        {
            var text = await page.Locator("body").InnerTextAsync(new() { Timeout = 5_000 });
            if (VerifyRegex().IsMatch(text))
            {
                return "Flexera asked for an identity verification code, which this job can't answer. Sign in once by hand, or use the bot account.";
            }
            return RefusedMessage;
        }

        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        if (IsLoginPage(page.Url))
        {
            return RefusedMessage;
        }

        if (!settings.IsSignInHost(page.Url))
        {
            return $"After sign-in the browser landed on an unexpected host ({new Uri(page.Url).Host}).";
        }

        ct.ThrowIfCancellationRequested();
        return null;
    }

    /// <summary>
    /// The site opens on "Open Cases" with only the signed-in user's own cases. Pick the configured tab (default "All Cases")
    /// and tick "All Company Cases", then apply, so the job sees what the team sees. A control that isn't there is skipped,
    /// and the returned warning (empty when none) goes into the run's message so a partial read doesn't look like a full one.
    /// </summary>
    private async Task<string> ChooseViewAsync(IPage page)
    {
        var changed = false;
        var warning = string.Empty;
        void Warn(string message)
        {
            Console.Error.WriteLine(message);
            warning += " " + message;
        }

        if (settings.CaseTab is { } tabName)
        {
            var tab = page.GetByRole(AriaRole.Tab, new() { Name = tabName, Exact = true })
                .Or(page.GetByRole(AriaRole.Link, new() { Name = tabName, Exact = true }))
                .Or(page.GetByRole(AriaRole.Button, new() { Name = tabName, Exact = true }));
            // The tabs can render after the network has gone quiet, so give them a while before calling one missing.
            var found = true;
            try
            {
                await tab.First.WaitForAsync(new() { Timeout = 15_000 });
            }
            catch (TimeoutException)
            {
                found = false;
            }

            if (found)
            {
                await tab.First.ClickAsync();
                await SettleAsync(page);
                changed = true;
            }
            else
            {
                Warn($"The case list has no \"{tabName}\" tab; reading the default view.");
            }
        }

        if (settings.AllCompanyCases)
        {
            // Flexera's box is a label-hidden lightning-input; the words sit in the next column of the same filter row
            // (div.slds-grid > span.labelClass > b). Find the row by its words, then its checkbox (CSS pierces shadow roots).
            // "Escalated" is built the same way, so the row's text is what tells them apart.
            var label = page.Locator("span.labelClass", new() { HasText = "All Company Cases" });
            if (await label.CountAsync() == 0)
            {
                // The filter panel isn't rendered until its "Filter" link (a plain javascript:void(0) link) is clicked.
                var filter = page.GetByRole(AriaRole.Link, new() { Name = "Filter", Exact = true });
                if (await filter.CountAsync() > 0 && await filter.First.IsVisibleAsync())
                {
                    await filter.First.ClickAsync();
                    try
                    {
                        await label.First.WaitForAsync(new() { Timeout = 10_000 });
                    }
                    catch (TimeoutException)
                    {
                        // Fall through: the lookups below report that the box is missing.
                    }
                }
            }

            var row = page.Locator("div.slds-grid").Filter(new() { Has = label });
            var box = row.Locator("input[type=checkbox]")
                .Or(page.GetByRole(AriaRole.Checkbox, new() { Name = "All Company Cases", Exact = false }))
                .Or(page.GetByLabel("All Company Cases", new() { Exact = false }));
            if (await box.CountAsync() > 0)
            {
                if (!await box.First.IsCheckedAsync())
                {
                    if (await TickAsync(row, box.First))
                    {
                        changed = true;
                    }
                    else
                    {
                        Warn("Couldn't tick \"All Company Cases\"; reading the account's own cases.");
                    }
                }
            }
            else
            {
                Warn("The case list has no \"All Company Cases\" box; reading the account's own cases.");
            }
        }

        var apply = page.GetByRole(AriaRole.Button, new() { Name = "Apply Filters", Exact = false });
        if (changed && await apply.CountAsync() > 0 && await apply.First.IsVisibleAsync())
        {
            await apply.First.ClickAsync();
        }
        if (changed)
        {
            await SettleAsync(page);
        }
        return warning;
    }

    /// <summary>
    /// Lightning checkboxes clip the real input out of sight and draw the tick box in its label
    /// (label.slds-checkbox__label > span.slds-checkbox_faux), so a pointer click aimed at the input lands on nothing.
    /// Click the visible label first; if that doesn't take, click the input from script, which still fires its change event.
    /// </summary>
    private static async Task<bool> TickAsync(ILocator row, ILocator box)
    {
        var faux = row.Locator("label.slds-checkbox__label");
        try
        {
            if (await faux.CountAsync() > 0 && await faux.First.IsVisibleAsync())
            {
                await faux.First.ClickAsync(new() { Timeout = 5_000 });
                if (await box.IsCheckedAsync())
                {
                    return true;
                }
            }
        }
        catch (TimeoutException)
        {
            // Try the script click below.
        }
        catch (PlaywrightException)
        {
            // Try the script click below.
        }

        await box.EvaluateAsync("el => el.click()");
        return await box.IsCheckedAsync();
    }

    private static async Task SettleAsync(IPage page)
    {
        await page.WaitForTimeoutAsync(2000);
        try
        {
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 15_000 });
        }
        catch (TimeoutException)
        {
            // What loaded is enough.
        }
    }

    /// <summary>
    /// Flexera's case table pages 10 rows at a time behind a "Show [10] entries" box. Pick its largest size first,
    /// so one page holds every case. Only a visible native select whose options are all numbers counts as that box.
    /// </summary>
    private static async Task ShowMostEntriesAsync(IPage page)
    {
        var selects = page.Locator("select");
        var count = await selects.CountAsync();
        for (var i = 0; i < count; i++)
        {
            var select = selects.Nth(i);
            if (!await select.IsVisibleAsync())
            {
                continue;
            }

            var labels = await select.Locator("option").AllInnerTextsAsync();
            var sizes = labels.Select(l => int.TryParse(l.Trim(), out var n) ? n : -1).ToList();
            if (sizes.Count < 2 || sizes.Any(n => n <= 0))
            {
                continue;
            }

            var biggest = sizes.IndexOf(sizes.Max());
            await select.SelectOptionAsync(new SelectOptionValue { Index = biggest });
            await page.WaitForTimeoutAsync(2000);
            try
            {
                await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 15_000 });
            }
            catch (TimeoutException)
            {
                // What loaded is enough; LoadMoreRowsAsync carries on from here.
            }
        }
    }

    /// <summary>
    /// The case list may load more rows as it scrolls, behind a "Load more" button, or a page at a time behind "Next".
    /// Stop once nothing new arrives.
    /// </summary>
    private async Task LoadMoreRowsAsync(IPage page, Func<int> responseCount, CancellationToken ct)
    {
        var quietRounds = 0;
        for (var i = 0; i < settings.MaxScrolls && quietRounds < 2; i++)
        {
            ct.ThrowIfCancellationRequested();
            var before = responseCount();

            var more = page.GetByRole(AriaRole.Button, new() { NameRegex = LoadMoreRegex() });
            var next = page.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true })
                .Or(page.GetByRole(AriaRole.Link, new() { Name = "Next", Exact = true }));
            if (await more.CountAsync() > 0 && await more.First.IsVisibleAsync())
            {
                await more.First.ClickAsync();
            }
            else if (await next.CountAsync() > 0 && await next.First.IsVisibleAsync() && await next.First.IsEnabledAsync() &&
                     await next.First.GetAttributeAsync("aria-disabled") != "true" &&
                     !((await next.First.GetAttributeAsync("class")) ?? string.Empty).Contains("disabled", StringComparison.OrdinalIgnoreCase))
            {
                await next.First.ClickAsync();
            }
            else
            {
                await page.Mouse.WheelAsync(0, 6000);
            }

            await page.WaitForTimeoutAsync(2000);
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = 15_000 });
            quietRounds = responseCount() > before ? 0 : quietRounds + 1;
        }
    }

    /// <summary>Only when FLEXERA_DEBUG_DIR is set (dev). The page holds case data, so never point it at shared storage.</summary>
    private async Task SaveDebugAsync(IPage page, string label)
    {
        if (settings.DebugDir is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(settings.DebugDir);
            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss");
            await page.ScreenshotAsync(new() { Path = Path.Combine(settings.DebugDir, $"{stamp}-{label}.png"), FullPage = true });
            var html = settings.Scrub(await page.ContentAsync());
            await File.WriteAllTextAsync(Path.Combine(settings.DebugDir, $"{stamp}-{label}.html"), html);
        }
        catch (Exception ex) when (ex is PlaywrightException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't save debug files: {ex.GetType().Name}");
        }
    }

    [GeneratedRegex(@"/(s/)?login(/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex LoginPathRegex();

    [GeneratedRegex(@"verify your identity|verification code", RegexOptions.IgnoreCase)]
    private static partial Regex VerifyRegex();

    [GeneratedRegex(@"^\s*(load|show|view)\s+more\b", RegexOptions.IgnoreCase)]
    private static partial Regex LoadMoreRegex();
}
