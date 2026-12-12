using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SivayaanCrm.Api.Data;
using SivayaanCrm.Api.Models;

namespace SivayaanCrm.Api.Controllers;

/// <summary>Field-visit reporting: what the engineers recorded, by day, week and month.</summary>
[ApiController, Route("api/reports")]
public class ReportsController(CrmDb db) : ControllerBase
{
    sealed record Visit(int Id, string AccountId, int? LeadId, string Outcome, DateTime Day);

    static string? StatusOf(string code) => Stages.VisitOutcomes.FirstOrDefault(o => o.Code == code)?.Status;
    static string? NameOf(string code) => Stages.VisitOutcomes.FirstOrDefault(o => o.Code == code)?.Label;

    /// <summary>Numbers for a set of visits. "Qualified / unqualified" count each facility once, by its latest visit in the set.</summary>
    static object Stats(List<Visit> visits)
    {
        var latest = visits.GroupBy(v => v.AccountId).Select(g => g.OrderByDescending(v => v.Day).ThenByDescending(v => v.Id).First()).ToList();
        int Facilities(string code) => visits.Where(v => v.Outcome == code).Select(v => v.AccountId).Distinct().Count();
        return new
        {
            visits = visits.Count,
            facilities = latest.Count,
            qualified = latest.Count(v => StatusOf(v.Outcome) == "Qualified"),
            unqualified = latest.Count(v => StatusOf(v.Outcome) == "Unqualified"),
            interested = Facilities("INTERESTED"),
            demo = Facilities("DEMO"),
            quote = Facilities("QUOTE"),
            outcomes = Stages.VisitOutcomes.ToDictionary(o => o.Code, o => new { visits = visits.Count(v => v.Outcome == o.Code), facilities = Facilities(o.Code) })
        };
    }

    [HttpGet("visits")]
    public async Task<object> Visits(int? productId, string period = "day")
    {
        var today = Rules.Today();
        var acts = await db.Activities.AsNoTracking().Where(a => a.Type == "Visit" && a.Outcome != null)
            .Select(a => new { a.Id, a.AccountId, a.LeadId, a.Outcome, a.Date }).ToListAsync();
        var leads = await db.Leads.AsNoTracking().Select(l => new { l.Id, l.AccountId, l.ProductId }).ToListAsync();
        var leadProduct = leads.ToDictionary(l => l.Id, l => l.ProductId);
        var accountProducts = leads.GroupBy(l => l.AccountId).ToDictionary(g => g.Key, g => g.Select(l => l.ProductId).ToHashSet());

        bool InProduct(string accountId, int? leadId)
        {
            if (productId is null) return true;
            if (leadId is not null && leadProduct.TryGetValue(leadId.Value, out var p)) return p == productId;
            return accountProducts.TryGetValue(accountId, out var set) && set.Contains(productId.Value);
        }

        var visits = acts.Where(a => InProduct(a.AccountId, a.LeadId))
            .Select(a => new Visit(a.Id, a.AccountId, a.LeadId, a.Outcome!, a.Date.AddMinutes(Rules.UtcOffsetMinutes).Date)).ToList();

        // Weeks start on Monday, months on the 1st (business time, IST by default).
        DateTime WeekStart(DateTime d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));
        DateTime MonthStart(DateTime d) => new(d.Year, d.Month, 1);
        List<Visit> Between(DateTime from, DateTime toExclusive) => visits.Where(v => v.Day >= from && v.Day < toExclusive).ToList();
        var tomorrow = today.AddDays(1);

        var summary = new
        {
            today = Stats(Between(today, tomorrow)),
            week = Stats(Between(WeekStart(today), tomorrow)),
            month = Stats(Between(MonthStart(today), tomorrow)),
            total = Stats(visits),
        };

        // Trend: last 14 days, 8 weeks or 6 months, oldest first, including empty periods.
        var trend = new List<object>();
        if (period == "month")
            for (var i = 5; i >= 0; i--) { var s = MonthStart(today).AddMonths(-i); trend.Add(Row(s, s.AddMonths(1), s.ToString("MMM yyyy"))); }
        else if (period == "week")
            for (var i = 7; i >= 0; i--) { var s = WeekStart(today).AddDays(-7 * i); trend.Add(Row(s, s.AddDays(7), $"{s:dd MMM} – {s.AddDays(6):dd MMM}")); }
        else
            for (var i = 13; i >= 0; i--) { var s = today.AddDays(-i); trend.Add(Row(s, s.AddDays(1), s.ToString("ddd dd MMM"))); }
        object Row(DateTime from, DateTime to, string label) => new { start = from, label, stats = Stats(Between(from, to)) };

        // Facilities whose latest visit shows interest: the ones to chase.
        string[] hot = ["INTERESTED", "DEMO", "QUOTE"];
        var latestByAccount = visits.GroupBy(v => v.AccountId).Select(g => g.OrderByDescending(v => v.Day).ThenByDescending(v => v.Id).First())
            .Where(v => hot.Contains(v.Outcome)).ToList();
        var ids = latestByAccount.Select(v => v.AccountId).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Name, a.Category, a.Landmark, a.City, a.Phone, contact = a.Contacts.OrderByDescending(c => c.IsDecisionMaker).Select(c => c.Name).FirstOrDefault() })
            .ToDictionaryAsync(a => a.Id);
        var leadInfo = await db.Leads.AsNoTracking().Where(l => ids.Contains(l.AccountId) && (productId == null || l.ProductId == productId))
            .Select(l => new { l.Id, l.AccountId, product = l.Product!.Name, l.Status, l.FollowUpDate, l.Converted }).ToListAsync();
        var interestedList = latestByAccount.Where(v => accounts.ContainsKey(v.AccountId)).Select(v =>
        {
            var a = accounts[v.AccountId];
            var l = leadInfo.Where(x => x.AccountId == v.AccountId).OrderByDescending(x => x.Id == v.LeadId).ThenBy(x => x.Converted).FirstOrDefault();
            return new
            {
                accountId = v.AccountId, account = a.Name, area = a.Landmark ?? a.City, a.Category, a.Phone, contact = a.contact,
                outcome = v.Outcome, outcomeLabel = NameOf(v.Outcome), visitedOn = v.Day,
                product = l?.product, leadStatus = l?.Status, followUpDate = l?.FollowUpDate, converted = l?.Converted ?? false
            };
        }).OrderByDescending(x => x.visitedOn).Take(500).ToList();

        return new
        {
            today, period, summary, trend, interested = interestedList,
            outcomes = Stages.VisitOutcomes.Select(o => new { code = o.Code, label = o.Label, tone = o.Tone, status = o.Status })
        };
    }
}
