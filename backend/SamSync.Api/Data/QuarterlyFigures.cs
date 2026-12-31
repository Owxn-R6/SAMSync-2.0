using System.Globalization;
using SamSyncOrbit.SharedData;

namespace SamSync.Api.Data;

/// <summary>
/// The quarterly management report's rules, worked out from plain records with no database (GET /api/reports/quarterly).
/// The page and the PDF only show what is here.
///
/// A customer is someone with a contract. Contracts that follow each other within 30 days are one spell. A spell that ended less
/// than 30 days ago is "waiting to see": still counted as a customer (retired customers are known to have left, so don't wait).
/// Dates a customer or product row was created are import dates on live, so they are never used. Nor is retired_at.
///
/// Services gained and lost come from contract dates (renewal_products) and account_products.ended_at, the only two sources that say
/// when something really happened. A product on no contract is held, but when it was added isn't known. A product is only "dropped"
/// when it was ended by hand, or the customer's following contract lists products and this isn't one of them: live often links no
/// products to a contract at all, and silence there isn't a loss.
/// </summary>
public static class QuarterlyFigures
{
    public const int GraceDays = 30;
    public static readonly IReadOnlyList<(string Id, string Group, string Title)> AllSections =
    [
        ("joining", "Customers", "Joining and leaving"), ("hot", "Customers", "HOT customers"), ("contact", "Customers", "Contact and reviews"),
        ("cases", "Customers", "Cases and satisfaction"), ("renewals", "Customers", "Next quarter's renewals"),
        ("services", "Services", "Services gained and lost"), ("grow", "Services", "Room to grow"),
        ("consultancy", "Teams", "Consultancy"), ("charged", "Teams", "Charged and free work"), ("workload", "Teams", "Workload"),
    ];
    public static readonly IReadOnlyList<string> DefaultSections = [.. AllSections.Select(s => s.Id).Where(id => id is not ("grow" or "workload"))];

    // ---- what goes in
    public sealed record Customer(Guid Id, string Name, bool Retired = false, string? RetiredReason = null, Guid? Cjt = null, Guid? Support = null, Guid? Intel = null, bool Managed = false);
    public sealed record Contract(Guid Id, Guid Account, DateOnly Start, DateOnly End, decimal? Value = null, bool NoticeServed = false, Guid? Owner = null, string Outcome = "Open", string? Answer = null);
    public sealed record Product(Guid Account, string Name, DateTimeOffset? EndedAt, IReadOnlyList<Guid> Contracts);
    public sealed record Hot(Guid Account, DateTimeOffset? Start, DateTimeOffset? End, string? Level = null, string? Reason = null);
    public sealed record Activity(Guid Account, DateOnly Date, bool Qbr);
    public sealed record Case(Guid Id, Guid? Account, Guid? Assigned, string Number, string? Title, string? Category, DateTimeOffset Opened, DateTimeOffset? Closed);
    public sealed record Survey(Guid Account, string Type, int Score, DateOnly On);
    public sealed record Project(Guid Id, Guid Account, Guid? Consultant, Guid? Cjt, string Name, string Status, bool Chargeable, bool Invoiced, decimal Revenue, decimal Profit,
        decimal PlannedHours, DateTimeOffset? Booked, DateOnly? Due, DateTimeOffset? Completed);
    public sealed record ProjectTask(Guid Project, Guid? User, decimal Planned, decimal? Actual, DateTimeOffset? Booked);
    public sealed record TimeEntry(Guid User, Guid Account, Guid? Project, DateOnly On, decimal Hours);
    public sealed record Person(Guid Id, string Name, string? Team);

    public sealed record Input(
        IReadOnlyList<Customer> Customers, IReadOnlyList<Contract> Contracts, IReadOnlyList<Product> Products, IReadOnlyList<Hot> Hot,
        IReadOnlyList<Activity> Activities, IReadOnlyList<Case> Cases, IReadOnlyList<Survey> Surveys, IReadOnlyList<Project> Projects,
        IReadOnlyList<ProjectTask> Tasks, IReadOnlyList<TimeEntry> Time, IReadOnlyList<Person> People)
    {
        public static readonly Input Empty = new([], [], [], [], [], [], [], [], [], [], []);
    }

    // ---- what comes out
    public sealed record Record(string Id, string Label, string? To = null);
    public sealed record Cell(object? V, string? To = null, IReadOnlyList<Record>? Records = null);
    public sealed record Column(string Label, string Type = "text");
    /// <summary>Private: person by person, so never in the PDF.</summary>
    public sealed record Table(string Name, IReadOnlyList<Column> Columns, IReadOnlyList<IReadOnlyList<Cell>> Rows, bool Private = false);
    public sealed record Figure(string Label, string Value, IReadOnlyList<Record>? Records = null, string? Note = null);
    public sealed record ChartRow(string Label, IReadOnlyList<decimal> Values);
    public sealed record Chart(string Title, IReadOnlyList<string> Series, IReadOnlyList<ChartRow> Rows);
    public sealed record Section(string Id, string Group, string Title, IReadOnlyList<Figure> Figures, Chart? Chart, IReadOnlyList<Table> Tables, IReadOnlyList<string> Notes);
    public sealed record TrendPoint(string Quarter, decimal? Value);
    /// <summary>Verdict: "better", "worse", or "" when there is nothing to judge.</summary>
    public sealed record Headline(string Id, string Label, string Value, string Change, string Direction, string Verdict, IReadOnlyList<TrendPoint> Trend, IReadOnlyList<Record> Records);
    public sealed record Insight(string Text, string Section);
    public sealed record QuarterRef(string Key, string Label);
    public sealed record Report(string Quarter, string Label, string From, string To, string AsOf, bool Partial, int Days, int TotalDays, bool Mine,
        IReadOnlyList<QuarterRef> Quarters, IReadOnlyList<Headline> Headlines, IReadOnlyList<Insight> Insights, IReadOnlyList<Section> Sections);

    // ---- quarters (Softcat's financial year starts 1 August)
    public readonly record struct Quarter(DateOnly Start)
    {
        public DateOnly End => Start.AddMonths(3).AddDays(-1);
        public int Number => (Start.Month - 8 + 12) % 12 / 3 + 1;
        public int Year => Start.Month >= 8 ? Start.Year + 1 : Start.Year;
        public string Key => $"FY{Year % 100:00}Q{Number}";
        public string Short => $"Q{Number} FY{Year % 100:00}";
        public string Label => $"{Short}, {Start.ToString("MMM yyyy", Uk)} to {End.ToString("MMM yyyy", Uk)}";
        public Quarter Add(int quarters) => new(Start.AddMonths(3 * quarters));
        public static Quarter Of(DateOnly day)
        {
            var months = (day.Month - 8 + 12) % 12;
            return new(new DateOnly(day.Year, day.Month, 1).AddMonths(-(months % 3)));
        }

        /// <summary>The one just finished while the current one is in its first 30 days.</summary>
        public static Quarter Default(DateOnly today) => today.DayNumber - Of(today).Start.DayNumber < 30 ? Of(today).Add(-1) : Of(today);
    }

    private static readonly CultureInfo Uk = CultureInfo.GetCultureInfo("en-GB");
    private static readonly DateOnly Never = DateOnly.MaxValue;

    private readonly record struct Span(DateOnly Start, DateOnly End, DateOnly RealEnd)
    {
        public bool Holds(DateOnly d) => Start <= d && End > d;
    }

    private static List<(DateOnly Start, DateOnly End)> Merge(IEnumerable<(DateOnly Start, DateOnly End)> ranges)
    {
        var merged = new List<(DateOnly Start, DateOnly End)>();
        foreach (var (start, end) in ranges.OrderBy(r => r.Start).ThenBy(r => r.End))
        {
            if (merged.Count > 0 && start.DayNumber <= merged[^1].End.DayNumber + GraceDays)
                merged[^1] = (merged[^1].Start, end > merged[^1].End ? end : merged[^1].End);
            else merged.Add((start, end));
        }
        return merged;
    }

    /// <summary>Everything about one window: who was a customer, who came and went.</summary>
    private sealed record Window(Quarter Q, DateOnly From, DateOnly AsOf, List<Guid> Opening, List<Guid> Closing, List<(Guid Id, DateOnly On)> Joined,
        List<(Guid Id, DateOnly On)> Returned, List<(Guid Id, DateOnly On)> Left, List<(Guid Id, DateOnly On)> Waiting)
    {
        public IReadOnlyList<Guid> Stayed => [.. Opening.Intersect(Closing)];
        public decimal? Kept => Opening.Count == 0 ? null : 100m * Stayed.Count / Opening.Count;
        public bool Has(DateOnly? d) => d is { } v && v >= From && v <= AsOf;
    }

    private sealed class Book
    {
        public readonly Dictionary<Guid, Customer> Customers;
        public readonly Dictionary<Guid, List<Span>> Spells = [];
        public readonly ILookup<Guid, Contract> Contracts;
        /// <summary>By customer and service name: when they held it.</summary>
        public readonly Dictionary<(Guid Account, string Name), List<Span>> Holdings = [];
        public readonly HashSet<(Guid Account, string Name)> Undated = [];
        private readonly HashSet<Guid> listing;

        public Book(Input data, DateOnly today)
        {
            Customers = data.Customers.ToDictionary(c => c.Id);
            var contracts = data.Contracts.Where(c => Customers.ContainsKey(c.Account) && c.End >= c.Start).ToList();
            Contracts = contracts.ToLookup(c => c.Account);
            foreach (var group in Contracts)
            {
                var retired = Customers[group.Key].Retired;
                Spells[group.Key] = [.. Merge(group.Select(c => (c.Start, c.End)))
                    .Select(s => new Span(s.Start, s.End.DayNumber + GraceDays >= today.DayNumber && !(retired && s.End < today) ? Never : s.End, s.End))];
            }

            var byId = contracts.ToDictionary(c => c.Id);
            listing = data.Products.SelectMany(p => p.Contracts).Where(byId.ContainsKey).ToHashSet();
            foreach (var group in data.Products.Where(p => Customers.ContainsKey(p.Account)).GroupBy(p => (p.Account, p.Name)))
            {
                DateOnly? ended = group.All(p => p.EndedAt is not null) ? group.Max(p => LondonClock.Date(p.EndedAt!.Value)) : null;
                var linked = group.SelectMany(p => p.Contracts).Distinct().Where(byId.ContainsKey).Select(id => (byId[id].Start, byId[id].End)).ToList();
                List<Span> spans;
                if (linked.Count == 0)
                {
                    Undated.Add(group.Key);
                    spans = [new(DateOnly.MinValue, ended ?? Never, ended ?? Never)];
                }
                else
                {
                    spans = [.. Merge(linked).Select(s =>
                    {
                        var dropped = s.End.DayNumber + GraceDays < today.DayNumber && Contracts[group.Key.Account].Any(c => listing.Contains(c.Id)
                            && c.End > s.End && c.Start.DayNumber <= s.End.DayNumber + GraceDays + 1);
                        var end = dropped ? s.End : Never;
                        if (ended is { } e && e < end) end = e;
                        return new Span(s.Start, end, end);
                    }).Where(s => s.End >= s.Start)];
                }
                Holdings[group.Key] = spans;
            }
        }

        public bool Member(Guid account, DateOnly day) => Spells.TryGetValue(account, out var s) && s.Any(x => x.Holds(day));

        public IEnumerable<string> Held(Guid account, DateOnly day)
            => Holdings.Where(h => h.Key.Account == account && h.Value.Any(s => s.Holds(day))).Select(h => h.Key.Name);

        /// <summary>The customer had a contract listing products before this day, so something new that day really is new.</summary>
        public bool ListedBefore(Guid account, DateOnly day) => Contracts[account].Any(c => c.Start < day && listing.Contains(c.Id));

        public Window Window(Quarter q, DateOnly asOf, DateOnly today)
        {
            var w = new Window(q, q.Start, asOf, [], [], [], [], [], []);
            foreach (var (id, spells) in Spells)
            {
                for (var i = 0; i < spells.Count; i++)
                {
                    var s = spells[i];
                    if (s.Start < q.Start && s.End >= q.Start) w.Opening.Add(id);
                    if (s.Holds(asOf)) w.Closing.Add(id);
                    if (w.Has(s.Start)) (i == 0 ? w.Joined : w.Returned).Add((id, s.Start));
                    if (s.End != Never && w.Has(s.End)) w.Left.Add((id, s.End));
                    if (s.End == Never && s.RealEnd < today && w.Has(s.RealEnd)) w.Waiting.Add((id, s.RealEnd));
                }
            }
            return w;
        }
    }

    // ---- small words
    private static string Money(decimal v) => v.ToString("C0", Uk);
    private static string Number(decimal v) => v.ToString("#,0.#", Uk);
    private static string Percent(decimal? v) => v is { } x ? $"{Math.Round(x, MidpointRounding.AwayFromZero):0}%" : "-";
    private static string Day(DateOnly d) => d.ToString("d MMM yyyy", Uk);
    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Plural(int n, string one, string? many = null) => $"{n} {(n == 1 ? one : many ?? one + "s")}";
    private static decimal? Ratio(decimal top, decimal bottom) => bottom == 0 ? null : 100m * top / bottom;

    public static Report Compute(Input data, Quarter q, DateOnly today, Guid? mineOf = null)
    {
        if (mineOf is { } me)
        {
            var mine = data.Customers.Where(c => c.Cjt == me).Select(c => c.Id).ToHashSet();
            data = data with
            {
                Customers = [.. data.Customers.Where(c => mine.Contains(c.Id))],
                Contracts = [.. data.Contracts.Where(c => mine.Contains(c.Account))],
                Products = [.. data.Products.Where(c => mine.Contains(c.Account))],
                Hot = [.. data.Hot.Where(c => mine.Contains(c.Account))],
                Activities = [.. data.Activities.Where(c => mine.Contains(c.Account))],
                Cases = [.. data.Cases.Where(c => c.Account is { } a && mine.Contains(a))],
                Surveys = [.. data.Surveys.Where(c => mine.Contains(c.Account))],
                Projects = [.. data.Projects.Where(c => mine.Contains(c.Account))],
                Time = [.. data.Time.Where(c => mine.Contains(c.Account))],
            };
        }

        var total = q.End.DayNumber - q.Start.DayNumber + 1;
        var asOf = today < q.End ? today : q.End;
        if (asOf < q.Start) asOf = q.Start;
        var partial = today < q.End;
        var days = asOf.DayNumber - q.Start.DayNumber + 1;
        var prev = q.Add(-1);
        // An unfinished quarter is held against the same number of days of the one before
        var prevAsOf = partial && prev.Start.AddDays(days - 1) < prev.End ? prev.Start.AddDays(days - 1) : prev.End;

        var book = new Book(data, today);
        var now = book.Window(q, asOf, today);
        var before = book.Window(prev, prevAsOf, today);
        // What we have now (customers, services, HOT) is held against how that quarter ended, so the change adds up
        var ended = book.Window(prev, prev.End, today);

        var names = data.Customers.ToDictionary(c => c.Id, c => c.Name);
        var people = data.People.ToDictionary(p => p.Id);
        string Name(Guid id) => names.GetValueOrDefault(id, "Unknown customer");
        Record Customer(Guid id, string? extra = null) => new(id.ToString(), extra is null ? Name(id) : $"{Name(id)}, {extra}", $"/accounts/{id}");
        List<Record> Customers(IEnumerable<Guid> ids) => [.. ids.OrderBy(Name, StringComparer.OrdinalIgnoreCase).Select(id => Customer(id))];
        List<Record> Dated(IEnumerable<(Guid Id, DateOnly On)> list) => [.. list.OrderBy(x => x.On).Select(x => Customer(x.Id, Day(x.On)))];
        Record ProjectRecord(Project p) => new(p.Id.ToString(), $"{Name(p.Account)}: {p.Name}", $"/consultancy/{p.Id}");
        Record CaseRecord(Case c) => new(c.Id.ToString(), $"{c.Number} {(c.Account is { } a ? Name(a) : "")}: {c.Title}".Trim(), $"/cases/{c.Id}");
        Record RenewalRecord(Contract c) => new(c.Id.ToString(), $"{Name(c.Account)}, ends {Day(c.End)}{(c.Value is { } v ? ", " + Money(v) : "")}", $"/accounts/{c.Account}");
        Cell CustomerCell(Guid id) => new(Name(id), $"/accounts/{id}");
        Cell Count<T>(IEnumerable<T> items, Func<T, Record> record)
        {
            var list = items.Select(record).ToList();
            return new(list.Count, Records: list);
        }

        // ---------------------------------------------------------------- HOT
        DateOnly? HotStart(Hot h) => h.Start is { } s ? LondonClock.Date(s) : null;
        DateOnly? HotEnd(Hot h) => h.End is { } e ? LondonClock.Date(e) : null;
        List<Hot> HotAt(DateOnly day) => [.. data.Hot.Where(h => (HotStart(h) is not { } s || s <= day) && (HotEnd(h) is not { } e || e > day))];
        List<Record> HotRecords(IEnumerable<Hot> list) => [.. list.Select(h => h.Account).Distinct().OrderBy(Name, StringComparer.OrdinalIgnoreCase).Select(a => Customer(a))];

        // ---------------------------------------------------------------- services per customer
        (decimal? Average, List<Record> Records, int None) Services(Window w)
        {
            var counts = w.Closing.Select(id => (id, Count: book.Held(id, w.AsOf).Count())).ToList();
            var with = counts.Where(c => c.Count > 0).ToList();
            return (with.Count == 0 ? null : (decimal)with.Sum(c => c.Count) / with.Count,
                [.. with.OrderByDescending(c => c.Count).ThenBy(c => Name(c.id)).Select(c => Customer(c.id, Plural(c.Count, "service")))], counts.Count - with.Count);
        }

        // ---------------------------------------------------------------- headline row
        var windows = Enumerable.Range(0, 8).Select(i => q.Add(i - 7)).Select(x => x == q ? now : book.Window(x, x.End < today ? x.End : today, today)).ToList();
        Headline Head(string id, string label, Func<Window, decimal?> value, int better, Func<decimal?, string> show, List<Record> records, bool percent = false, bool level = false)
        {
            var (a, b) = (value(now), value(level ? ended : before));
            var diff = a is { } x && b is { } y ? Math.Round(x - y, percent ? 0 : 1, MidpointRounding.AwayFromZero) : (decimal?)null;
            var direction = diff is > 0 ? "up" : diff is < 0 ? "down" : "same";
            var change = diff is null ? "Nothing to compare with"
                : diff == 0 ? $"Same as {prev.Short}"
                : $"{(diff > 0 ? "Up" : "Down")} {Number(Math.Abs(diff.Value))}{(percent ? " points" : "")} on {prev.Short}";
            var verdict = diff is null or 0 ? "" : Math.Sign(diff.Value) == better ? "better" : "worse";
            return new(id, label, show(a), change, diff is null ? "same" : direction, verdict,
                [.. windows.Select(w => new TrendPoint(w.Q.Short, value(w) is { } v ? Math.Round(v, 2) : null))], records);
        }

        var hotNow = HotAt(asOf);
        var services = Services(now);
        var lostOpening = now.Opening.Except(now.Closing).ToList();
        string Plain(decimal? v) => v is { } x ? Number(x) : "-";
        List<Headline> headlines =
        [
            Head("customers", "Customers now", w => w.Closing.Count, 1, Plain, Customers(now.Closing), level: true),
            Head("joined", "Joined", w => w.Joined.Count, 1, Plain, Dated(now.Joined)),
            Head("left", "Left", w => w.Left.Count, -1, Plain, Dated(now.Left)),
            Head("kept", "Customers kept", w => w.Kept, 1, Percent, Customers(lostOpening), percent: true),
            Head("services", "Services per customer", w => w == now ? services.Average : Services(w).Average, 1, v => v is { } x ? x.ToString("0.0", Uk) : "-", services.Records, level: true),
            Head("hot", "HOT now", w => HotAt(w.AsOf).Select(h => h.Account).Distinct().Count(), -1, Plain, HotRecords(hotNow), level: true),
        ];

        var insights = new List<(int Weight, Insight Insight)>();
        void Say(int weight, string section, string text) => insights.Add((weight, new(text, section)));
        var sections = new List<Section>();
        void Add(string id, IReadOnlyList<Figure> figures, Chart? chart, IReadOnlyList<Table> tables, params string?[] notes)
        {
            var s = AllSections.First(x => x.Id == id);
            sections.Add(new(id, s.Group, s.Title, figures, chart, tables, [.. notes.OfType<string>()]));
        }

        // ---------------------------------------------------------------- 1 joining and leaving
        {
            var noContract = data.Customers.Where(c => !book.Spells.ContainsKey(c.Id)).ToList();
            var unknown = noContract.Where(c => c.Retired).Select(c => c.Id).ToList();
            var others = noContract.Where(c => !c.Retired).Select(c => c.Id).ToList();
            (decimal Value, bool Known) ValueAt(Guid id)
            {
                var all = book.Contracts[id].Where(c => c.Start <= q.Start).ToList();
                var cover = all.Where(c => c.End >= q.Start).ToList();
                if (cover.Count == 0 && all.Count > 0) cover = [all.MaxBy(c => c.End)!];
                return (cover.Sum(c => c.Value ?? 0), cover.Count > 0 && cover.All(c => c.Value is not null));
            }
            var values = now.Opening.Select(id => (id, V: ValueAt(id))).Where(x => x.V.Known).ToList();
            var keptValue = Ratio(values.Where(x => now.Closing.Contains(x.id)).Sum(x => x.V.Value), values.Sum(x => x.V.Value));
            string Why(Guid id)
            {
                if (book.Customers[id].RetiredReason is { Length: > 0 } reason) return reason;
                var last = book.Contracts[id].MaxBy(c => c.End);
                return last?.Answer == "Leaving" ? "Said they were leaving" : last?.NoticeServed == true ? "Served notice" : "No reason recorded";
            }
            List<IReadOnlyList<Cell>> who =
            [
                .. now.Joined.Select(x => (x, What: "Joined", Why: "")).Concat(now.Returned.Select(x => (x, What: "Returned", Why: "")))
                    .Concat(now.Left.Select(x => (x, What: "Left", Why: Why(x.Id)))).Concat(now.Waiting.Select(x => (x, What: "Ended, waiting to see", Why: Why(x.Id))))
                    .OrderBy(r => r.x.On).Select(r => (IReadOnlyList<Cell>)[CustomerCell(r.x.Id), new(r.What), new(Iso(r.x.On)), new(r.Why)]),
                .. unknown.Select(id => (IReadOnlyList<Cell>)[CustomerCell(id), new("Left, date not known"), new(null), new(Why(id))]),
            ];
            Add("joining",
                [
                    new($"At the start", Number(now.Opening.Count), Customers(now.Opening)),
                    new("Joined", Number(now.Joined.Count), Dated(now.Joined)),
                    new("Returned", Number(now.Returned.Count), Dated(now.Returned)),
                    new("Left", Number(now.Left.Count), Dated(now.Left)),
                    new(partial ? "Now" : "At the end", Number(now.Closing.Count), Customers(now.Closing)),
                    new("Customers kept", Percent(now.Kept), Customers(now.Stayed)),
                    new("Value kept", Percent(keptValue), Customers(values.Where(x => now.Closing.Contains(x.id)).Select(x => x.id)),
                        $"Value known for {values.Count} of {Plural(now.Opening.Count, "customer")} at the start"),
                ],
                new("Customers joining and leaving, by quarter", ["Joined", "Left"],
                    [.. windows.Select(w => new ChartRow(w.Q.Short, [w.Joined.Count, w.Left.Count]))]),
                [new("Who and why", [new("Customer"), new("What happened"), new("Date", "date"), new("Why")], who)],
                now.Waiting.Count > 0 ? $"{Plural(now.Waiting.Count, "contract")} ended within the last {GraceDays} days with nothing to follow yet. They're still counted as customers." : null,
                unknown.Count > 0 ? $"{Plural(unknown.Count, "retired customer has", "retired customers have")} no contract to date them by, so are left out of the counts." : null,
                others.Count > 0 ? $"{Plural(others.Count, "customer has", "customers have")} no contract dates, so aren't counted." : null);

            var hotLeft = now.Left.Count(l => data.Hot.Any(h => h.Account == l.Id));
            if (now.Left.Count > 0)
                Say(100 + now.Left.Count, "joining", $"{Plural(now.Left.Count, "customer")} left, {Versus(now.Left.Count, before.Left.Count)}."
                    + (hotLeft > 0 ? $" {(hotLeft == now.Left.Count ? hotLeft == 1 ? "They had" : "All had" : hotLeft == 1 ? "One had" : $"{hotLeft} had")} been HOT." : ""));
            else if (before.Left.Count > 0) Say(40, "joining", $"No customers left, down from {before.Left.Count}.");
            if (now.Joined.Count != before.Joined.Count)
                Say(70 + Math.Abs(now.Joined.Count - before.Joined.Count), "joining", $"{Plural(now.Joined.Count, "customer")} joined, {Versus(now.Joined.Count, before.Joined.Count)}.");
        }

        // ---------------------------------------------------------------- 2 HOT
        {
            var started = data.Hot.Where(h => now.Has(HotStart(h))).ToList();
            var cleared = data.Hot.Where(h => now.Has(HotEnd(h))).ToList();
            var durations = cleared.Where(h => h.Start is not null).Select(h => HotEnd(h)!.Value.DayNumber - HotStart(h)!.Value.DayNumber).Order().ToList();
            decimal? usual = durations.Count == 0 ? null : (durations[(durations.Count - 1) / 2] + durations[durations.Count / 2]) / 2m;
            var again = data.Hot.Where(h => HotStart(h) is { } s && s > asOf.AddYears(-1) && s <= asOf).GroupBy(h => h.Account).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Add("hot",
                [
                    new("Newly HOT", Number(started.Count), HotRecords(started)),
                    new("Cleared", Number(cleared.Count), HotRecords(cleared)),
                    new(partial ? "Still HOT" : "HOT at the end", Number(HotRecords(hotNow).Count), HotRecords(hotNow)),
                    new("Usual days to clear", usual is { } u ? Number(u) : "-", HotRecords(cleared.Where(h => h.Start is not null))),
                    new("HOT more than once in a year", Number(again.Count), Customers(again)),
                ],
                new("Newly HOT and cleared, by quarter", ["Newly HOT", "Cleared"],
                    [.. windows.Select(w => new ChartRow(w.Q.Short, [data.Hot.Count(h => w.Has(HotStart(h))), data.Hot.Count(h => w.Has(HotEnd(h)))]))]),
                [new("HOT in the quarter", [new("Customer"), new("Level"), new("Since", "date"), new("Cleared", "date"), new("Reason")],
                    [.. data.Hot.Where(h => (HotStart(h) is not { } s || s <= asOf) && (HotEnd(h) is not { } e || e >= q.Start))
                        .OrderByDescending(h => HotStart(h) ?? DateOnly.MinValue)
                        .Select(h => (IReadOnlyList<Cell>)[CustomerCell(h.Account), new(h.Level), new(HotStart(h) is { } s ? Iso(s) : null),
                            new(HotEnd(h) is { } e && e <= asOf ? Iso(e) : null), new(string.IsNullOrWhiteSpace(h.Reason) ? "No reason recorded" : h.Reason)])])],
                "Only the level a customer started at is kept, so changes of level aren't shown.");
            var (a, b) = (HotRecords(hotNow).Count, HotAt(prev.End).Select(h => h.Account).Distinct().Count());
            if (a != b) Say(60 + Math.Abs(a - b) * 2, "hot", $"HOT customers: {a}, {Versus(a, b)}.");
        }

        // ---------------------------------------------------------------- 3 contact and reviews
        {
            var talked = data.Activities.Where(a => now.Has(a.Date)).Select(a => a.Account).ToHashSet();
            var reviewed = data.Activities.Where(a => a.Qbr && now.Has(a.Date)).Select(a => a.Account).ToHashSet();
            var withQbr = now.Closing.Where(reviewed.Contains).ToList();
            var spoken = now.Closing.Where(talked.Contains).ToList();
            var quiet = now.Closing.Except(spoken).ToList();
            DateOnly? Last(Guid id) => data.Activities.Where(a => a.Account == id && a.Date <= asOf).Select(a => (DateOnly?)a.Date).Max();
            Add("contact",
                [
                    new("Had a QBR", Percent(Ratio(withQbr.Count, now.Closing.Count)), Customers(withQbr)),
                    new("Any contact logged", Percent(Ratio(spoken.Count, now.Closing.Count)), Customers(spoken)),
                    new("Nobody has spoken to", Number(quiet.Count), Customers(quiet)),
                ],
                new("Customers with a QBR or any contact, by quarter", ["QBR", "Any contact"],
                    [.. windows.Select(w => new ChartRow(w.Q.Short, [
                        data.Activities.Where(a => a.Qbr && w.Has(a.Date)).Select(a => a.Account).Distinct().Count(w.Closing.Contains),
                        data.Activities.Where(a => w.Has(a.Date)).Select(a => a.Account).Distinct().Count(w.Closing.Contains)]))]),
                [new("Customers with no contact logged this quarter", [new("Customer"), new("Last contact", "date")],
                    [.. quiet.OrderBy(Name).Select(id => (IReadOnlyList<Cell>)[CustomerCell(id), new(Last(id) is { } d ? Iso(d) : null)])])],
                "Contact means an activity logged on the customer.");
            if (quiet.Count > 0) Say(30 + quiet.Count, "contact", $"{Plural(quiet.Count, "customer has", "customers have")} had no contact logged this quarter.");
        }

        // ---------------------------------------------------------------- 4 cases and satisfaction
        {
            DateOnly Opened(Case c) => LondonClock.Date(c.Opened);
            DateOnly? Closed(Case c) => c.Closed is { } d ? LondonClock.Date(d) : null;
            var opened = data.Cases.Where(c => now.Has(Opened(c))).ToList();
            var closed = data.Cases.Where(c => now.Has(Closed(c))).ToList();
            var openedBefore = data.Cases.Count(c => before.Has(Opened(c)));
            (int Answers, decimal? Nps, List<Record> Records) Nps(Window w)
            {
                var list = data.Surveys.Where(s => s.Type == "NPS" && w.Has(s.On)).ToList();
                return (list.Count, list.Count == 0 ? null : Math.Round(100m * (list.Count(s => s.Score >= 9) - list.Count(s => s.Score <= 6)) / list.Count),
                    [.. list.OrderBy(s => s.On).Select((s, i) => new Record($"nps{i}", $"{Name(s.Account)}: {s.Score} on {Day(s.On)}", $"/accounts/{s.Account}"))]);
            }
            var nps = Nps(now);
            var csat = data.Surveys.Where(s => s.Type == "CSAT" && now.Has(s.On)).ToList();
            var categories = opened.GroupBy(c => string.IsNullOrWhiteSpace(c.Category) ? CaseAnalytics.Uncategorised : c.Category!)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
            Add("cases",
                [
                    new("Opened", Number(opened.Count), [.. opened.Select(CaseRecord)]),
                    new("Closed", Number(closed.Count), [.. closed.Select(CaseRecord)]),
                    new("NPS", nps.Nps is { } n ? Number(n) : "-", nps.Records, Plural(nps.Answers, "answer")),
                    new("CSAT out of 5", csat.Count == 0 ? "-" : csat.Average(s => (decimal)s.Score).ToString("0.0", Uk),
                        [.. csat.OrderBy(s => s.On).Select((s, i) => new Record($"csat{i}", $"{Name(s.Account)}: {s.Score} on {Day(s.On)}", $"/accounts/{s.Account}"))], Plural(csat.Count, "answer")),
                    new("Opened per customer", now.Closing.Count == 0 ? "-" : ((decimal)opened.Count / now.Closing.Count).ToString("0.0", Uk), [.. opened.Select(CaseRecord)]),
                ],
                new("Top categories of cases opened", ["Cases"], [.. categories.Take(5).Select(g => new ChartRow(g.Key, [g.Count()]))]),
                [
                    new("Categories", [new("Category"), new("Opened", "number")], [.. categories.Select(g => (IReadOnlyList<Cell>)[new(g.Key), Count(g, CaseRecord)])]),
                    new("By customer", [new("Customer"), new("Opened", "number"), new("Closed", "number")],
                        [.. opened.Concat(closed).Where(c => c.Account is not null).Select(c => c.Account!.Value).Distinct().OrderBy(Name)
                            .Select(a => (IReadOnlyList<Cell>)[CustomerCell(a), Count(opened.Where(c => c.Account == a), CaseRecord), Count(closed.Where(c => c.Account == a), CaseRecord)])]),
                ]);
            if (openedBefore > 0 && Math.Abs(opened.Count - openedBefore) >= Math.Max(3, openedBefore / 4))
                Say(35, "cases", $"{Plural(opened.Count, "case")} opened, {Versus(opened.Count, openedBefore)}.");
            var npsBefore = Nps(before);
            if (nps.Answers >= 5 && npsBefore.Answers >= 5 && Math.Abs(nps.Nps!.Value - npsBefore.Nps!.Value) >= 10)
                Say(45, "cases", $"NPS was {nps.Nps}, {Versus((int)nps.Nps, (int)npsBefore.Nps)}.");
        }

        // ---------------------------------------------------------------- 5 next quarter's renewals
        {
            var next = q.Add(1);
            var due = data.Contracts.Where(c => c.End >= next.Start && c.End <= next.End && book.Customers.TryGetValue(c.Account, out var a) && !a.Retired)
                .OrderBy(c => c.End).ToList();
            bool AtRisk(Contract c) => c.Outcome is "At risk" or "Lost" || c.Answer is "Leaving" or "Not sure";
            var valued = due.Where(c => c.Value is not null).ToList();
            var risk = due.Where(AtRisk).ToList();
            Add("renewals",
                [
                    new($"Ending in {next.Short}", Number(due.Count), [.. due.Select(RenewalRecord)]),
                    new("Value", valued.Count == 0 ? "-" : Money(valued.Sum(c => c.Value!.Value)), [.. valued.Select(RenewalRecord)], $"Value known for {valued.Count} of {Plural(due.Count, "contract")}"),
                    new("At risk", Number(risk.Count), [.. risk.Select(RenewalRecord)]),
                    new("Notice served", Number(due.Count(c => c.NoticeServed)), [.. due.Where(c => c.NoticeServed).Select(RenewalRecord)]),
                    new("No owner", Number(due.Count(c => c.Owner is null)), [.. due.Where(c => c.Owner is null).Select(RenewalRecord)]),
                ],
                null,
                [new($"Contracts ending in {next.Short}", [new("Customer"), new("Ends", "date"), new("Value (£)", "number"), new("At risk"), new("Notice served"), new("Owner")],
                    [.. due.Select(c => (IReadOnlyList<Cell>)[CustomerCell(c.Account), new(Iso(c.End)), new(c.Value), new(AtRisk(c) ? "Yes" : "No"),
                        new(c.NoticeServed ? "Yes" : "No"), new(c.Owner is { } o && people.TryGetValue(o, out var p) ? p.Name : "Nobody")])])],
                "At risk: marked at risk or lost, or the customer said they're leaving or aren't sure.");
            if (risk.Count > 0) Say(50 + risk.Count, "renewals", $"{risk.Count} of {Plural(due.Count, "renewal")} in {next.Short} {(risk.Count == 1 ? "is" : "are")} at risk.");
        }

        // ---------------------------------------------------------------- 6 services gained and lost
        {
            var newcomers = now.Joined.Concat(now.Returned).Select(x => x.Id).ToHashSet();
            var leavers = now.Left.ToDictionary(x => x.Id, x => x.On);
            var added = new List<(Guid Account, string Name, DateOnly On)>();
            var dropped = new List<(Guid Account, string Name, DateOnly On)>();
            var withNew = new List<(Guid Account, string Name)>();
            var withLeft = new List<(Guid Account, string Name)>();
            foreach (var ((account, service), spans) in book.Holdings)
            {
                if (leavers.TryGetValue(account, out var leftOn))
                {
                    if (spans.Any(s => s.Start <= leftOn && s.End >= leftOn)) withLeft.Add((account, service));
                    continue;
                }
                if (newcomers.Contains(account))
                {
                    if (spans.Any(s => s.Holds(asOf))) withNew.Add((account, service));
                    continue;
                }
                foreach (var s in spans)
                {
                    if (now.Has(s.Start) && book.ListedBefore(account, s.Start)) added.Add((account, service, s.Start));
                    if (s.End != Never && now.Has(s.End) && book.Member(account, s.End)) dropped.Add((account, service, s.End));
                }
            }
            Record Change((Guid Account, string Name, DateOnly On) x) => Customer(x.Account, $"{x.Name}, {Day(x.On)}");
            Record Holding((Guid Account, string Name) x) => Customer(x.Account, x.Name);
            var serviceNames = book.Holdings.Keys.Select(k => k.Name).Distinct().ToList();
            var held = now.Closing.ToDictionary(id => id, id => book.Held(id, asOf).ToHashSet());
            var rows = serviceNames.Select(n => (Name: n, Held: held.Where(h => h.Value.Contains(n)).Select(h => h.Key).ToList(),
                    Added: added.Where(x => x.Name == n).ToList(), Dropped: dropped.Where(x => x.Name == n).ToList(),
                    New: withNew.Where(x => x.Name == n).ToList(), Left: withLeft.Where(x => x.Name == n).ToList()))
                .Where(r => r.Held.Count + r.Added.Count + r.Dropped.Count + r.Left.Count > 0)
                .OrderByDescending(r => r.Added.Count - r.Dropped.Count).ThenByDescending(r => r.Held.Count).ThenBy(r => r.Name).ToList();
            var undated = book.Undated.Count(u => now.Closing.Contains(u.Account));
            Add("services",
                [
                    new("Added by existing customers", Number(added.Count), [.. added.Select(Change)]),
                    new("Dropped by existing customers", Number(dropped.Count), [.. dropped.Select(Change)]),
                    new("Taken by new customers", Number(withNew.Count), [.. withNew.Select(Holding)]),
                    new("Lost with customers who left", Number(withLeft.Count), [.. withLeft.Select(Holding)]),
                ],
                new("Services added and dropped by existing customers", ["Added", "Dropped"],
                    [.. rows.Where(r => r.Added.Count + r.Dropped.Count > 0).Take(6).Select(r => new ChartRow(r.Name, [r.Added.Count, r.Dropped.Count]))]),
                [new("By service", [new("Service"), new("Customers now", "number"), new("Added", "number"), new("Dropped", "number"), new("Net change", "number"), new("With new customers", "number"), new("With leavers", "number")],
                    [.. rows.Select(r => (IReadOnlyList<Cell>)[new(r.Name), Count(r.Held, id => Customer(id)), Count(r.Added, Change), Count(r.Dropped, Change),
                        new(r.Added.Count - r.Dropped.Count, Records: [.. r.Added.Concat(r.Dropped).Select(Change)]), Count(r.New, Holding), Count(r.Left, Holding)])])],
                "Worked out from the products on each contract, and products ended by hand. Licences read from Snow Atlas or another platform aren't counted.",
                undated > 0 ? $"{Plural(undated, "product is", "products are")} on no contract, so when {(undated == 1 ? "it was" : "they were")} added isn't known." : null);
            if (added.Count + dropped.Count > 0)
                Say(55 + Math.Abs(added.Count - dropped.Count), "services", $"Existing customers added {Plural(added.Count, "service")} and dropped {dropped.Count}.");
        }

        // ---------------------------------------------------------------- 7 room to grow
        {
            var held = now.Closing.ToDictionary(id => id, id => book.Held(id, asOf).Order().ToList());
            var one = held.Where(h => h.Value.Count == 1).Select(h => h.Key).ToList();
            var unmanaged = now.Closing.Where(id => !book.Customers[id].Managed).ToList();
            Add("grow",
                [
                    new("One service only", Number(one.Count), Customers(one)),
                    new("Without the managed service", Number(unmanaged.Count), Customers(unmanaged)),
                ],
                null,
                [new("Customers with room to grow", [new("Customer"), new("Services", "number"), new("What they have"), new("Managed service")],
                    [.. one.Union(unmanaged).OrderBy(Name).Select(id => (IReadOnlyList<Cell>)[CustomerCell(id), new(held[id].Count), new(string.Join(", ", held[id])),
                        new(book.Customers[id].Managed ? "Yes" : "No")])])],
                services.None > 0 ? $"{Plural(services.None, "customer has", "customers have")} no products recorded." : null,
                "The managed service is as recorded today.");
        }

        // ---------------------------------------------------------------- 8, 9, 10 the teams
        var projects = data.Projects.Where(p => p.Status != "Cancelled").ToList();
        var byProject = projects.ToDictionary(p => p.Id);
        var tasks = data.Tasks.Where(t => byProject.ContainsKey(t.Project)).ToLookup(t => t.Project);
        DateOnly? Booked(Project p) => p.Booked is { } b ? LondonClock.BookedDate(b) : null;
        DateOnly? Completed(Project p) => p.Status == "Completed" && p.Completed is { } c ? LondonClock.Date(c) : null;
        // Hours by the day they were worked: a task's time taken on its booked day; a project with none uses its time entries
        var hours = new List<(Guid? Project, Guid Account, Guid? User, DateOnly? On, decimal Hours)>();
        foreach (var p in projects)
        {
            var taken = tasks[p.Id].Where(t => t.Actual is > 0).ToList();
            hours.AddRange(taken.Select(t => ((Guid?)p.Id, p.Account, t.User ?? p.Consultant, t.Booked is { } b ? LondonClock.BookedDate(b) : Completed(p), t.Actual!.Value)));
            if (taken.Count == 0) hours.AddRange(data.Time.Where(t => t.Project == p.Id).Select(t => ((Guid?)p.Id, p.Account, (Guid?)t.User, (DateOnly?)t.On, t.Hours)));
        }
        decimal? Planned(Project p) => tasks[p.Id].Sum(t => t.Planned) is > 0 and var sum ? sum : p.PlannedHours > 0 ? p.PlannedHours : null;
        decimal Taken(Project p) => hours.Where(h => h.Project == p.Id).Sum(h => h.Hours);
        bool OpenAt(Project p, DateOnly day) => (Booked(p) is not { } b || b <= day) && (p.Status != "Completed" || Completed(p) is { } c && c > day);
        List<Project> FinishedIn(Window w) => [.. projects.Where(p => w.Has(Completed(p)))];
        var finished = FinishedIn(now);
        {
            var started = projects.Where(p => now.Has(Booked(p))).ToList();
            var open = projects.Where(p => OpenAt(p, asOf)).ToList();
            var dated = finished.Where(p => p.Due is not null).ToList();
            var onTime = dated.Where(p => Completed(p) <= p.Due).ToList();
            var timed = finished.Where(p => Planned(p) is not null && Taken(p) > 0).ToList();
            var charged = finished.Where(p => p.Chargeable).ToList();
            var uninvoiced = projects.Where(p => p.Chargeable && !p.Invoiced && p.Status == "Completed" && (Completed(p) is not { } c || c <= asOf)).ToList();
            var noStart = projects.Count(p => p.Booked is null);
            Add("consultancy",
                [
                    new("Started", Number(started.Count), [.. started.Select(ProjectRecord)]),
                    new("Finished", Number(finished.Count), [.. finished.Select(ProjectRecord)]),
                    new(partial ? "Still open" : "Open at the end", Number(open.Count), [.. open.Select(ProjectRecord)]),
                    new("Finished on time", Percent(Ratio(onTime.Count, dated.Count)), [.. onTime.Select(ProjectRecord)], $"Due date known for {dated.Count} of {finished.Count}"),
                    new("Hours taken against planned", timed.Count == 0 ? "-" : $"{Number(timed.Sum(Taken))} of {Number(timed.Sum(p => Planned(p)!.Value))}", [.. timed.Select(ProjectRecord)], $"Both known for {timed.Count} of {finished.Count}"),
                    new("Revenue on finished work", Money(charged.Sum(p => p.Revenue)), [.. charged.Select(ProjectRecord)]),
                    new("Gross profit", Money(charged.Sum(p => p.Profit)), [.. charged.Select(ProjectRecord)]),
                    new("Finished, not invoiced", Number(uninvoiced.Count), [.. uninvoiced.Select(ProjectRecord)]),
                ],
                new("Projects started and finished, by quarter", ["Started", "Finished"],
                    [.. windows.Select(w => new ChartRow(w.Q.Short, [projects.Count(p => w.Has(Booked(p))), FinishedIn(w).Count]))]),
                [new("Projects in the quarter", [new("Project"), new("Customer"), new("Status"), new("Started", "date"), new("Due", "date"), new("Finished", "date"), new("Planned hours", "number"), new("Hours taken", "number"), new("Revenue (£)", "number"), new("Invoiced")],
                    [.. started.Union(finished).Union(open).Union(uninvoiced).OrderBy(p => p.Name).Select(p => (IReadOnlyList<Cell>)[new(p.Name, $"/consultancy/{p.Id}"), CustomerCell(p.Account), new(p.Status),
                        new(Booked(p) is { } b ? Iso(b) : null), new(p.Due is { } d ? Iso(d) : null), new(Completed(p) is { } c ? Iso(c) : null), new(Planned(p)), new(Taken(p) is > 0 and var t ? t : null),
                        new(p.Chargeable ? p.Revenue : 0m), new(p.Chargeable ? p.Invoiced ? "Yes" : "No" : "Free")])])],
                noStart > 0 ? $"{Plural(noStart, "project has", "projects have")} no booked date, so can't be counted as started." : null);
            if (uninvoiced.Count > 0)
                Say(48 + uninvoiced.Count, "consultancy", $"{Plural(uninvoiced.Count, "finished project hasn't", "finished projects haven't")} been invoiced ({Money(uninvoiced.Sum(p => p.Revenue))}).");
        }
        {
            (List<Project> Charged, List<Project> Free, decimal ChargedHours, decimal FreeHours) Split(Window w)
            {
                var inWindow = hours.Where(h => h.Project is not null && w.Has(h.On)).ToList();
                var worked = inWindow.Select(h => byProject[h.Project!.Value]).Union(FinishedIn(w)).ToList();
                return (worked.Where(p => p.Chargeable).ToList(), worked.Where(p => !p.Chargeable).ToList(),
                    inWindow.Where(h => byProject[h.Project!.Value].Chargeable).Sum(h => h.Hours), inWindow.Where(h => !byProject[h.Project!.Value].Chargeable).Sum(h => h.Hours));
            }
            var a = Split(now);
            var b = Split(before);
            var share = Ratio(a.FreeHours, a.FreeHours + a.ChargedHours);
            var shareBefore = Ratio(b.FreeHours, b.FreeHours + b.ChargedHours);
            var freeBy = hours.Where(h => h.Project is not null && now.Has(h.On) && !byProject[h.Project!.Value].Chargeable).GroupBy(h => h.Account)
                .OrderByDescending(g => g.Sum(h => h.Hours)).ToList();
            var undated = hours.Where(h => h.On is null).Sum(h => h.Hours);
            Add("charged",
                [
                    new("Charged projects", Number(a.Charged.Count), [.. a.Charged.Select(ProjectRecord)]),
                    new("Free projects", Number(a.Free.Count), [.. a.Free.Select(ProjectRecord)]),
                    new("Charged hours", Number(a.ChargedHours), [.. a.Charged.Select(ProjectRecord)]),
                    new("Free hours", Number(a.FreeHours), [.. a.Free.Select(ProjectRecord)]),
                    new("Free share of hours", Percent(share), [.. a.Free.Select(ProjectRecord)]),
                ],
                new("Charged and free hours, by quarter", ["Charged hours", "Free hours"],
                    [.. windows.Select(w => (w.Q.Short, S: Split(w))).Select(x => new ChartRow(x.Short, [x.S.ChargedHours, x.S.FreeHours]))]),
                [new("Customers with the most free work", [new("Customer"), new("Free hours", "number"), new("Projects", "number")],
                    [.. freeBy.Select(g => (IReadOnlyList<Cell>)[CustomerCell(g.Key), new(g.Sum(h => h.Hours)), Count(g.Select(h => byProject[h.Project!.Value]).Distinct(), ProjectRecord)])])],
                "Hours are the time taken on project tasks, by the day each was booked.",
                undated > 0 ? $"{Number(undated)} hours have no date, so are in no quarter." : null);
            if (share is { } s && shareBefore is { } sb && Math.Abs(s - sb) >= 8)
                Say(65 + (int)Math.Abs(s - sb) / 5, "charged", $"Free work was {Percent(s)} of hours, {(s > sb ? "up" : "down")} from {Percent(sb)}.");
        }
        {
            var other = data.Time.Where(t => t.Project is null || !byProject.ContainsKey(t.Project.Value)).Where(t => now.Has(t.On)).ToList();
            var rows = data.People.Select(person =>
                {
                    var open = projects.Where(p => (p.Consultant == person.Id || p.Cjt == person.Id) && OpenAt(p, asOf)).ToList();
                    var worked = hours.Where(h => h.User == person.Id && now.Has(h.On)).Sum(h => h.Hours) + other.Where(t => t.User == person.Id).Sum(t => t.Hours);
                    var handled = data.Cases.Where(c => c.Assigned == person.Id && (now.Has(LondonClock.Date(c.Opened)) || c.Closed is { } d && now.Has(LondonClock.Date(d)))).ToList();
                    var looks = now.Closing.Where(id => book.Customers[id] is var c && (c.Cjt == person.Id || c.Support == person.Id || c.Intel == person.Id)).ToList();
                    return (person, open, worked, handled, looks);
                })
                .Where(r => r.open.Count + r.handled.Count + r.looks.Count > 0 || r.worked > 0)
                .OrderBy(r => r.person.Team ?? "No team").ThenBy(r => r.person.Name).ToList();
            var teams = rows.GroupBy(r => string.IsNullOrWhiteSpace(r.person.Team) ? "No team" : r.person.Team!).OrderBy(g => g.Key).ToList();
            List<Column> columns = [new("Open projects", "number"), new("Hours recorded", "number"), new("Cases handled", "number"), new("Customers looked after", "number")];
            Add("workload",
                [
                    new("Open projects", Number(rows.SelectMany(r => r.open).Distinct().Count()), [.. rows.SelectMany(r => r.open).Distinct().Select(ProjectRecord)]),
                    new("Hours recorded", Number(rows.Sum(r => r.worked))),
                    new("Cases handled", Number(rows.Sum(r => r.handled.Count)), [.. rows.SelectMany(r => r.handled).Select(CaseRecord)]),
                ],
                new("Hours recorded by team", ["Hours"], [.. teams.Select(g => new ChartRow(g.Key, [g.Sum(r => r.worked)]))]),
                [
                    new("By team", [new("Team"), .. columns], [.. teams.Select(g => (IReadOnlyList<Cell>)[new(g.Key), Count(g.SelectMany(r => r.open).Distinct(), ProjectRecord),
                        new(g.Sum(r => r.worked)), Count(g.SelectMany(r => r.handled), CaseRecord), Count(g.SelectMany(r => r.looks).Distinct(), id => Customer(id))])]),
                    new("By person", [new("Person"), new("Team"), .. columns], [.. rows.Select(r => (IReadOnlyList<Cell>)[new(r.person.Name), new(r.person.Team ?? "No team"),
                        Count(r.open, ProjectRecord), new(r.worked), Count(r.handled, CaseRecord), Count(r.looks, id => Customer(id))])], Private: true),
                ],
                "For balancing work between people and teams. It doesn't measure how well anyone works.");
        }

        var top = insights.OrderByDescending(i => i.Weight).Take(6).Select(i => i.Insight).ToList();
        return new(q.Key, q.Label, Iso(q.Start), Iso(q.End), Iso(asOf), partial, days, total, mineOf is not null,
            [.. Enumerable.Range(0, 8).Select(i => Quarter.Of(today).Add(-i)).Select(x => new QuarterRef(x.Key, x.Label))],
            headlines, top, sections);

        static string Versus(int a, int b) => a > b ? $"up from {b}" : a < b ? $"down from {b}" : "the same as the quarter before";
    }
}
