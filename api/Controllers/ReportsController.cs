using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SivayaanCrm.Api.Data;
using SivayaanCrm.Api.Models;

namespace SivayaanCrm.Api.Controllers;

/// <summary>Field-visit reporting: what the engineers recorded, by day, week and month, and the records behind every number.</summary>
[ApiController, Route("api/reports")]
public class ReportsController(CrmDb db) : ControllerBase
{
    sealed record Visit(int Id, string AccountId, int? LeadId, string Outcome, DateTime Day, string? Notes);

    static string? StatusOf(string code) => Stages.VisitOutcomes.FirstOrDefault(o => o.Code == code)?.Status;
    static string? NameOf(string code) => Stages.VisitOutcomes.FirstOrDefault(o => o.Code == code)?.Label ?? code;

    // The numbers and the lists behind them share these rules, so a count always matches its list.
    static Visit Latest(IEnumerable<Visit> visits) => visits.OrderByDescending(v => v.Day).ThenByDescending(v => v.Id).First();
    static bool IsHot(string code) => code is "INTERESTED" or "DEMO" or "QUOTE";
    // Every facility is in exactly one group, by its latest visit, so Qualified + In progress + Unqualified = Facilities visited.
    static string GroupOf(string code) => StatusOf(code) switch { "Qualified" => "Qualified", "Unqualified" => "Unqualified", _ => "InProgress" };

    /// <summary>Numbers for a set of visits. Every facility is counted once, by its latest visit in the set, so the groups and the per-outcome
    /// rows each add up to "facilities". "visits" counts every visit, so repeat visits make it larger than "facilities".</summary>
    static object Stats(List<Visit> visits, DateTime? from, DateTime? to)
    {
        var latest = visits.GroupBy(v => v.AccountId).Select(g => Latest(g)).ToList();
        int Facilities(string code) => latest.Count(v => v.Outcome == code);
        return new
        {
            from = from?.ToString("yyyy-MM-dd"),
            to = to?.ToString("yyyy-MM-dd"),
            visits = visits.Count,
            facilities = latest.Count,
            qualified = latest.Count(v => GroupOf(v.Outcome) == "Qualified"),
            inProgress = latest.Count(v => GroupOf(v.Outcome) == "InProgress"),
            unqualified = latest.Count(v => GroupOf(v.Outcome) == "Unqualified"),
            interested = Facilities("INTERESTED"),
            demo = Facilities("DEMO"),
            quote = Facilities("QUOTE"),
            outcomes = Stages.VisitOutcomes.ToDictionary(o => o.Code, o => new { visits = visits.Count(v => v.Outcome == o.Code), facilities = Facilities(o.Code) })
        };
    }

    /// <summary>All recorded visits (in business time), optionally only those about one product.</summary>
    async Task<List<Visit>> LoadVisits(int? productId)
    {
        var acts = await db.Activities.AsNoTracking().Where(a => a.Type == "Visit" && a.Outcome != null)
            .Select(a => new { a.Id, a.AccountId, a.LeadId, a.Outcome, a.Date, a.Notes }).ToListAsync();
        var leads = await db.Leads.AsNoTracking().Select(l => new { l.Id, l.AccountId, l.ProductId }).ToListAsync();
        var leadProduct = leads.ToDictionary(l => l.Id, l => l.ProductId);
        var accountProducts = leads.GroupBy(l => l.AccountId).ToDictionary(g => g.Key, g => g.Select(l => l.ProductId).ToHashSet());

        bool InProduct(string accountId, int? leadId)
        {
            if (productId is null) return true;
            if (leadId is not null && leadProduct.TryGetValue(leadId.Value, out var p)) return p == productId;
            return accountProducts.TryGetValue(accountId, out var set) && set.Contains(productId.Value);
        }

        return acts.Where(a => InProduct(a.AccountId, a.LeadId))
            .Select(a => new Visit(a.Id, a.AccountId, a.LeadId, a.Outcome!, a.Date.AddMinutes(Rules.UtcOffsetMinutes).Date, a.Notes)).ToList();
    }

    [HttpGet("visits")]
    public async Task<object> Visits(int? productId, string period = "day")
    {
        var today = Rules.Today();
        var visits = await LoadVisits(productId);

        // Weeks start on Monday, months on the 1st (business time, IST by default).
        DateTime WeekStart(DateTime d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
        DateTime MonthStart(DateTime d) => new(d.Year, d.Month, 1);
        List<Visit> Between(DateTime from, DateTime to) => visits.Where(v => v.Day >= from && v.Day <= to).ToList(); // both ends inclusive

        var summary = new
        {
            today = Stats(Between(today, today), today, today),
            week = Stats(Between(WeekStart(today), today), WeekStart(today), today),
            month = Stats(Between(MonthStart(today), today), MonthStart(today), today),
            total = Stats(visits, null, null),
        };

        // Trend: last 14 days, 8 weeks or 6 months, oldest first, including empty periods.
        var trend = new List<object>();
        object Row(DateTime from, DateTime to, string label) => new { start = from, end = to, label, stats = Stats(Between(from, to), from, to) };
        if (period == "month")
            for (var i = 5; i >= 0; i--) { var s = MonthStart(today).AddMonths(-i); trend.Add(Row(s, s.AddMonths(1).AddDays(-1), s.ToString("MMM yyyy"))); }
        else if (period == "week")
            for (var i = 7; i >= 0; i--) { var s = WeekStart(today).AddDays(-7 * i); trend.Add(Row(s, s.AddDays(6), $"{s:dd MMM} – {s.AddDays(6):dd MMM}")); }
        else
            for (var i = 13; i >= 0; i--) { var s = today.AddDays(-i); trend.Add(Row(s, s, s.ToString("ddd dd MMM"))); }

        // Facilities whose latest visit shows interest: the ones to chase.
        var latestByAccount = visits.GroupBy(v => v.AccountId).Select(g => Latest(g)).Where(v => IsHot(v.Outcome)).ToList();
        var rows = await Describe(latestByAccount.Select(v => (v, 1, NameOf(v.Outcome) ?? "")).ToList(), productId);

        return new
        {
            today, period, summary, trend,
            interested = rows.Take(500),
            outcomes = Stages.VisitOutcomes.Select(o => new { code = o.Code, label = o.Label, tone = o.Tone, status = o.Status })
        };
    }

    /// <summary>The facilities / visits behind one number. metric: visits, facilities, qualified, unqualified, or a visit outcome code
    /// (INTERESTED, DEMO, QUOTE, CLOSED ...). from / to are inclusive dates; leave both out for all time.</summary>
    [HttpGet("visits/details")]
    public async Task<object> Details(string metric, DateTime? from, DateTime? to, int? productId)
    {
        var visits = (await LoadVisits(productId)).Where(v => (from is null || v.Day >= from.Value.Date) && (to is null || v.Day <= to.Value.Date)).ToList();
        var groups = visits.GroupBy(v => v.AccountId).ToList();
        string History(IEnumerable<Visit> vs) => string.Join(" → ", vs.OrderBy(v => v.Day).ThenBy(v => v.Id).Select(v => NameOf(v.Outcome)));

        List<(Visit Visit, int Count, string History)> picked;
        string title;
        switch (metric.ToLowerInvariant())
        {
            case "visits":
                title = "Visits recorded";
                picked = visits.Select(v => (v, 1, NameOf(v.Outcome) ?? "")).ToList();
                break;
            case "facilities":
                title = "Facilities visited";
                picked = groups.Select(g => (Latest(g), g.Count(), History(g))).ToList();
                break;
            case "qualified":
            case "unqualified":
            case "inprogress":
                var group = metric.ToLowerInvariant() switch { "qualified" => "Qualified", "unqualified" => "Unqualified", _ => "InProgress" };
                title = group switch { "Qualified" => "Qualified leads", "Unqualified" => "Unqualified leads", _ => "In progress" };
                picked = groups.Where(g => GroupOf(Latest(g).Outcome) == group).Select(g => (Latest(g), g.Count(), History(g))).ToList();
                break;
            default:
                // A visit outcome: the facilities whose latest visit in the period had this outcome.
                var code = metric.ToUpperInvariant();
                title = NameOf(code) ?? metric;
                picked = groups.Where(g => Latest(g).Outcome == code).Select(g => (Latest(g), g.Count(), History(g))).ToList();
                break;
        }

        var items = await Describe(picked, productId);
        return new { title, metric, from = from?.ToString("yyyy-MM-dd"), to = to?.ToString("yyyy-MM-dd"), total = items.Count, items = items.Take(1000) };
    }

    /// <summary>Adds the facility, contact and lead details to each picked visit, newest first.</summary>
    async Task<List<object>> Describe(List<(Visit Visit, int Count, string History)> picked, int? productId)
    {
        var ids = picked.Select(p => p.Visit.AccountId).Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Name, a.Category, a.Landmark, a.City, a.Phone, contact = a.Contacts.OrderByDescending(c => c.IsDecisionMaker).Select(c => c.Name).FirstOrDefault() })
            .ToDictionaryAsync(a => a.Id);
        var leadInfo = await db.Leads.AsNoTracking().Where(l => ids.Contains(l.AccountId) && (productId == null || l.ProductId == productId))
            .Select(l => new { l.Id, l.AccountId, product = l.Product!.Name, l.Status, l.FollowUpDate, l.Converted }).ToListAsync();
        return picked.Where(p => accounts.ContainsKey(p.Visit.AccountId)).OrderByDescending(p => p.Visit.Day).ThenByDescending(p => p.Visit.Id).Select(p =>
        {
            var v = p.Visit;
            var a = accounts[v.AccountId];
            var l = leadInfo.Where(x => x.AccountId == v.AccountId).OrderByDescending(x => x.Id == v.LeadId).ThenBy(x => x.Converted).FirstOrDefault();
            return (object)new
            {
                accountId = v.AccountId, account = a.Name, area = a.Landmark ?? a.City, a.Category, a.Phone, contact = a.contact,
                outcome = v.Outcome, outcomeLabel = NameOf(v.Outcome), visitedOn = v.Day, notes = v.Notes, visitCount = p.Count, history = p.History,
                product = l?.product, leadStatus = l?.Status, followUpDate = l?.FollowUpDate, converted = l?.Converted ?? false
            };
        }).ToList();
    }
}
