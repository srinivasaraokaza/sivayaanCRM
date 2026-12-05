using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SivayaanCrm.Api.Data;
using SivayaanCrm.Api.Models;

namespace SivayaanCrm.Api.Controllers;

/// <summary>The marketing campaign plan: its start date and rescheduling of planned follow-ups (e.g. when a field engineer is on leave).</summary>
[ApiController, Route("api/campaign")]
public class CampaignController(CrmDb db) : ControllerBase
{
    async Task<DateTime> GetStart()
    {
        var v = (await db.Settings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Seeder.CampaignKey))?.Value;
        return DateTime.TryParse(v, out var d) ? d.Date : Seeder.DefaultCampaignStart;
    }

    [HttpGet]
    public async Task<object> Get()
    {
        var today = Rules.Today();
        var start = await GetStart();
        var open = db.Leads.AsNoTracking().Where(l => !l.Converted && l.Status != "Unqualified" && l.FollowUpDate != null);
        var overdue = await open.CountAsync(l => l.FollowUpDate < today);
        var upcoming = await open.Where(l => l.FollowUpDate >= today).GroupBy(l => l.FollowUpDate!.Value).Select(g => new { date = g.Key, count = g.Count() })
            .OrderBy(x => x.date).Take(21).ToListAsync();
        var notStarted = await Seeder.NotStarted(db).AsNoTracking().CountAsync();
        return new { startDate = start, today, started = today >= start, daysToStart = (start - today).Days, notStarted, overdue, upcoming };
    }

    public record SetStart(DateTime StartDate);

    /// <summary>Change the campaign start date; plans for leads nobody has worked yet move by the same number of days.</summary>
    [HttpPut("start")]
    public async Task<IActionResult> SetStartDate(SetStart req)
    {
        var newStart = req.StartDate.Date;
        if (newStart.Year < 2020 || newStart.Year > 2100) return BadRequest("Enter a valid start date.");
        var delta = (newStart - await GetStart()).Days;
        var moved = 0;
        if (delta != 0)
        {
            foreach (var l in await Seeder.NotStarted(db).Where(l => l.FollowUpDate != null).ToListAsync())
            {
                l.FollowUpDate = l.FollowUpDate!.Value.AddDays(delta);
                moved++;
            }
        }
        var s = await db.Settings.FindAsync(Seeder.CampaignKey);
        if (s is null) db.Settings.Add(new Setting { Key = Seeder.CampaignKey, Value = newStart.ToString("yyyy-MM-dd") });
        else s.Value = newStart.ToString("yyyy-MM-dd");
        await db.SaveChangesAsync();
        return Ok(new { startDate = newStart, moved });
    }

    /// <summary>Start the campaign again from today: unworked leads are re-planned by priority and other overdue follow-ups move to today.</summary>
    [HttpPost("reset")]
    public async Task<object> Reset()
    {
        var today = Rules.Today();
        var fresh = await Seeder.NotStarted(db).ToListAsync();
        foreach (var l in fresh) l.FollowUpDate = today.AddDays(Seeder.StartOffset(l.Priority));
        var freshIds = fresh.Select(l => l.Id).ToHashSet();
        var overdue = (await db.Leads.Where(l => !l.Converted && l.Status != "Unqualified" && l.FollowUpDate < today).ToListAsync())
            .Where(l => !freshIds.Contains(l.Id)).ToList();
        foreach (var l in overdue) l.FollowUpDate = today;
        var s = await db.Settings.FindAsync(Seeder.CampaignKey);
        if (s is null) db.Settings.Add(new Setting { Key = Seeder.CampaignKey, Value = today.ToString("yyyy-MM-dd") });
        else s.Value = today.ToString("yyyy-MM-dd");
        await db.SaveChangesAsync();
        return new { startDate = today, replanned = fresh.Count, overdueMoved = overdue.Count };
    }

    public record Postpone(DateTime FromDate, int Days, int? ProductId = null);

    /// <summary>Push planned follow-ups dated on or after FromDate out by Days (e.g. a field engineer is on leave). Negative Days pulls them in.</summary>
    [HttpPost("postpone")]
    public async Task<IActionResult> PostponeFollowUps(Postpone req)
    {
        if (req.Days == 0 || req.Days < -365 || req.Days > 365) return BadRequest("Enter a number of days between 1 and 365.");
        var from = req.FromDate.Date;
        var leads = await db.Leads.Where(l => !l.Converted && l.Status != "Unqualified" && l.FollowUpDate != null && l.FollowUpDate >= from
            && (req.ProductId == null || l.ProductId == req.ProductId)).ToListAsync();
        var today = Rules.Today();
        foreach (var l in leads)
        {
            var d = l.FollowUpDate!.Value.AddDays(req.Days);
            l.FollowUpDate = d < today && req.Days < 0 ? today : d;
        }
        await db.SaveChangesAsync();
        return Ok(new { moved = leads.Count });
    }
}
