using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SivayaanCrm.Api.Data;
using SivayaanCrm.Api.Models;

namespace SivayaanCrm.Api.Controllers;

/// <summary>
/// Sends marketing messages through the WhatsApp Business Cloud API (Meta) using an approved message template.
/// Configure on the server (appsettings.Production.json or environment variables, e.g. WhatsApp__Cloud__AccessToken):
///   WhatsApp:Cloud:PhoneNumberId, WhatsApp:Cloud:AccessToken (permanent token), WhatsApp:Cloud:ApiVersion (default v21.0),
///   WhatsApp:Cloud:DailyLimit (default 200 messages a day),
///   WhatsApp:Cloud:Templates:HMS = { Name, Language, HeaderImageUrl | HeaderMediaId }  (key = product code; "Default" is the fallback).
/// The template's one body variable {{1}} is filled with the business name. If the template has an image header, give HeaderImageUrl
/// (public https link) or HeaderMediaId (an id uploaded to WhatsApp).
/// </summary>
[ApiController, Route("api/whatsapp/cloud")]
public class WhatsAppCloudController(CrmDb db, IConfiguration config, IHttpClientFactory http, ILogger<WhatsAppCloudController> log) : ControllerBase
{
    const string SentSubject = "WhatsApp template sent";
    IConfigurationSection Cloud => config.GetSection("WhatsApp:Cloud");

    record Tpl(string Name, string Language, string? HeaderImageUrl, string? HeaderMediaId);

    Tpl? TemplateFor(string productCode)
    {
        var t = Cloud.GetSection("Templates");
        var s = t.GetSection(productCode.ToUpperInvariant());
        if (!s.Exists() || string.IsNullOrWhiteSpace(s["Name"])) s = t.GetSection("Default");
        if (!s.Exists() || string.IsNullOrWhiteSpace(s["Name"])) return null;
        return new Tpl(s["Name"]!.Trim(), string.IsNullOrWhiteSpace(s["Language"]) ? "en" : s["Language"]!.Trim(), s["HeaderImageUrl"]?.Trim(), s["HeaderMediaId"]?.Trim());
    }

    bool Configured => !string.IsNullOrWhiteSpace(Cloud["PhoneNumberId"]) && !string.IsNullOrWhiteSpace(Cloud["AccessToken"]);
    int DailyLimit => int.TryParse(Cloud["DailyLimit"], out var n) && n > 0 ? n : 200;

    static DateTime StartOfTodayUtc() => Rules.Today().AddMinutes(-Rules.UtcOffsetMinutes);

    [HttpGet]
    public async Task<object> Status()
    {
        var sentToday = await db.Activities.CountAsync(a => a.Subject.StartsWith(SentSubject) && a.Date >= StartOfTodayUtc());
        var products = await db.Products.AsNoTracking().Select(p => p.Code).ToListAsync();
        return new
        {
            configured = Configured,
            dailyLimit = DailyLimit, sentToday,
            templates = products.Select(c => new { product = c, template = TemplateFor(c)?.Name }).Where(x => x.template != null)
        };
    }

    public record SendRequest(List<int>? LeadIds, bool Force = false);
    record Outcome(int LeadId, string Account, bool Ok, string Message);

    /// <summary>Send the product's approved template to each lead's WhatsApp mobile number and log it.</summary>
    [HttpPost("send")]
    public async Task<IActionResult> Send(SendRequest r)
    {
        if (!Configured) return BadRequest("WhatsApp Cloud API is not set up on the server yet (WhatsApp:Cloud:PhoneNumberId and AccessToken).");
        var ids = (r.LeadIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return BadRequest("Choose at least one lead.");
        if (ids.Count > 100) return BadRequest("Send to at most 100 leads at a time.");

        var leads = await db.Leads.Include(l => l.Account).ThenInclude(a => a!.Contacts).Include(l => l.Product).Where(l => ids.Contains(l.Id)).ToListAsync();
        var sentToday = await db.Activities.CountAsync(a => a.Subject.StartsWith(SentSubject) && a.Date >= StartOfTodayUtc());
        var recent = DateTime.UtcNow.AddHours(-24);
        var results = new List<Outcome>();
        var client = http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);

        foreach (var l in leads)
        {
            var name = l.Account!.Name;
            string? Fail(string why) { results.Add(new Outcome(l.Id, name, false, why)); return null; }

            if (l.Converted) { Fail("Already a customer."); continue; }
            if (l.ConsentSource is { } cs && (cs.StartsWith("Replied STOP") || cs.StartsWith("Withdrawn"))) { Fail("They asked not to be messaged (opted out)."); continue; }
            var mobile = l.Account.Contacts.OrderByDescending(c => c.IsDecisionMaker).Select(c => ReachController.Mobile(c.Phone)).FirstOrDefault(m => m != null) ?? ReachController.Mobile(l.Account.Phone);
            if (mobile is null) { Fail("No WhatsApp-capable mobile number."); continue; }
            var tpl = TemplateFor(l.Product!.Code);
            if (tpl is null) { Fail($"No approved template is configured for {l.Product.Name}."); continue; }
            if (!r.Force && await db.Activities.AnyAsync(a => a.LeadId == l.Id && a.Subject.StartsWith(SentSubject) && a.Date >= recent)) { Fail("Already sent in the last 24 hours."); continue; }
            if (sentToday >= DailyLimit) { Fail($"Daily limit of {DailyLimit} messages reached. Try again tomorrow."); continue; }

            var (ok, detail) = await SendTemplate(client, "91" + mobile, tpl, name);
            if (!ok) { Fail(detail); continue; }

            sentToday++;
            var now = DateTime.UtcNow;
            l.LastContactDate = now;
            l.FollowUpDate = Rules.Today().AddDays(3);
            if (l.Status == "New") l.Status = "Contacted";
            db.Activities.Add(new Activity
            {
                AccountId = l.AccountId, LeadId = l.Id, Type = "WhatsApp", Date = now,
                Subject = $"{SentSubject} ({l.Product.Name})", Notes = $"Template {tpl.Name} to +91 {mobile}. Message id {detail}"
            });
            await db.SaveChangesAsync();
            results.Add(new Outcome(l.Id, name, true, "Sent"));
            if (leads.Count > 1) await Task.Delay(120); // stay well inside the API's rate limit
        }

        foreach (var id in ids.Where(i => leads.All(l => l.Id != i))) results.Add(new Outcome(id, $"Lead {id}", false, "Lead not found."));
        return Ok(new { sent = results.Count(x => x.Ok), failed = results.Count(x => !x.Ok), sentToday, dailyLimit = DailyLimit, results });
    }

    /// <summary>Calls the Cloud API. Returns the WhatsApp message id on success, or a readable reason on failure.</summary>
    async Task<(bool, string)> SendTemplate(HttpClient client, string to, Tpl t, string businessName)
    {
        var components = new List<object>();
        if (!string.IsNullOrEmpty(t.HeaderImageUrl)) components.Add(new { type = "header", parameters = new[] { new { type = "image", image = new { link = t.HeaderImageUrl } } } });
        else if (!string.IsNullOrEmpty(t.HeaderMediaId)) components.Add(new { type = "header", parameters = new[] { new { type = "image", image = new { id = t.HeaderMediaId } } } });
        // Template variables can't contain line breaks, tabs or runs of spaces.
        var text = Regex.Replace(businessName, @"[\r\n\t]+|\s{2,}", " ").Trim();
        if (text.Length > 60) text = text[..60];
        components.Add(new { type = "body", parameters = new[] { new { type = "text", text } } });

        var body = new { messaging_product = "whatsapp", to, type = "template", template = new { name = t.Name, language = new { code = t.Language }, components } };
        var version = string.IsNullOrWhiteSpace(Cloud["ApiVersion"]) ? "v21.0" : Cloud["ApiVersion"]!.Trim();
        var req = new HttpRequestMessage(HttpMethod.Post, $"{(string.IsNullOrWhiteSpace(Cloud["BaseUrl"]) ? "https://graph.facebook.com" : Cloud["BaseUrl"]!.TrimEnd('/'))}/{version}/{Cloud["PhoneNumberId"]!.Trim()}/messages")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Cloud["AccessToken"]!.Trim());
        try
        {
            using var res = await client.SendAsync(req);
            var json = await res.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (res.IsSuccessStatusCode && doc.RootElement.TryGetProperty("messages", out var m) && m.GetArrayLength() > 0)
                return (true, m[0].GetProperty("id").GetString() ?? "");
            var msg = "WhatsApp refused the message.";
            if (doc.RootElement.TryGetProperty("error", out var e))
            {
                var code = e.TryGetProperty("code", out var c) ? c.ToString() : "";
                var detail = e.TryGetProperty("error_data", out var d) && d.TryGetProperty("details", out var dd) ? dd.GetString() : e.TryGetProperty("message", out var mm) ? mm.GetString() : null;
                msg = $"{detail ?? msg} (code {code})";
            }
            log.LogWarning("WhatsApp send failed ({Status}): {Body}", (int)res.StatusCode, json);
            return (false, msg);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning(ex, "WhatsApp send error");
            return (false, "Could not reach WhatsApp. Check the server's internet access and try again.");
        }
    }
}
