using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SivayaanCrm.Api.Data;
using SivayaanCrm.Api.Models;

namespace SivayaanCrm.Api.Controllers;

/// <summary>
/// Sends marketing WhatsApp messages to leads through the SivaCom messaging service, which holds the Meta token,
/// the approved templates (one per product, in its Applications section under Templates.Marketing) and does the
/// sending, retries and delivery tracking. The CRM decides who may be messaged and logs what was sent.
/// Configure on the server (appsettings.Production.json, or environment variables such as SivaCom__Secret):
///   SivaCom:BaseUrl   SivaCom's address as this server reaches it, e.g. http://localhost:6073
///   SivaCom:ClientId  this application's Code in SivaCom's config, e.g. sivayaan-crm
///   SivaCom:KeyId, SivaCom:Secret  the same values as that application's key in SivaCom's config
///   SivaCom:DailyLimit (default 200 messages a day)
/// Each message carries the lead's product code (SivaCom picks that product's template, else its Default one)
/// and one body value, {{1}} = the business name.
/// </summary>
[ApiController, Route("api/whatsapp/cloud")]
public class WhatsAppCloudController(CrmDb db, IConfiguration config, IHttpClientFactory http, ILogger<WhatsAppCloudController> log) : ControllerBase
{
    const string SentSubject = "WhatsApp template sent";
    IConfigurationSection SivaCom => config.GetSection("SivaCom");

    bool Configured => new[] { "BaseUrl", "ClientId", "KeyId", "Secret" }.All(k => !string.IsNullOrWhiteSpace(SivaCom[k]));
    int DailyLimit => int.TryParse(SivaCom["DailyLimit"], out var n) && n > 0 ? n : 200;

    static DateTime StartOfTodayUtc() => Rules.Today().AddMinutes(-Rules.UtcOffsetMinutes);

    [HttpGet]
    public async Task<object> Status()
    {
        var sentToday = await db.Activities.CountAsync(a => a.Subject.StartsWith(SentSubject) && a.Date >= StartOfTodayUtc());
        return new { configured = Configured, via = "SivaCom", dailyLimit = DailyLimit, sentToday };
    }

    public record SendRequest(List<int>? LeadIds, bool Force = false);
    record Outcome(int LeadId, string Account, bool Ok, string Message);

    /// <summary>Queue the product's approved template in SivaCom for each eligible lead, and log it.</summary>
    [HttpPost("send")]
    public async Task<IActionResult> Send(SendRequest r)
    {
        if (!Configured) return BadRequest("WhatsApp sending is not set up on the server yet (SivaCom:BaseUrl, ClientId, KeyId and Secret).");
        var ids = (r.LeadIds ?? []).Distinct().ToList();
        if (ids.Count == 0) return BadRequest("Choose at least one lead.");
        if (ids.Count > 100) return BadRequest("Send to at most 100 leads at a time.");

        var leads = await db.Leads.Include(l => l.Account).ThenInclude(a => a!.Contacts).Include(l => l.Product).Where(l => ids.Contains(l.Id)).ToListAsync();
        var sentToday = await db.Activities.CountAsync(a => a.Subject.StartsWith(SentSubject) && a.Date >= StartOfTodayUtc());
        var recent = DateTime.UtcNow.AddHours(-24);
        var results = new List<Outcome>();

        // Who may be messaged is decided here; SivaCom only sends.
        var batch = new List<(Lead Lead, string Mobile, string Reference)>();
        foreach (var l in leads)
        {
            var name = l.Account!.Name;
            void Fail(string why) => results.Add(new Outcome(l.Id, name, false, why));

            if (l.Converted) { Fail("Already a customer."); continue; }
            if (l.ConsentSource is { } cs && (cs.StartsWith("Replied STOP") || cs.StartsWith("Withdrawn"))) { Fail("They asked not to be messaged (opted out)."); continue; }
            var mobile = l.Account.Contacts.OrderByDescending(c => c.IsDecisionMaker).Select(c => ReachController.Mobile(c.Phone)).FirstOrDefault(m => m != null) ?? ReachController.Mobile(l.Account.Phone);
            if (mobile is null) { Fail("No WhatsApp-capable mobile number."); continue; }
            if (!r.Force && await db.Activities.AnyAsync(a => a.LeadId == l.Id && a.Subject.StartsWith(SentSubject) && a.Date >= recent)) { Fail("Already sent in the last 24 hours."); continue; }
            if (sentToday + batch.Count >= DailyLimit) { Fail($"Daily limit of {DailyLimit} messages reached. Try again tomorrow."); continue; }

            // Unique per send, so a deliberate resend (Force) is a new message in SivaCom.
            batch.Add((l, mobile, $"crm-lead-{l.Id}-{Guid.NewGuid():N}"));
        }

        if (batch.Count > 0)
        {
            var (answers, error) = await QueueInSivaCom(batch.Select(b => new
            {
                clientReference = b.Reference,
                phone = "+91" + b.Mobile,
                product = b.Lead.Product!.Code,
                parameters = new[] { BusinessName(b.Lead.Account!.Name) },
            }).ToList());

            foreach (var (l, mobile, reference) in batch)
            {
                var name = l.Account!.Name;
                if (error is not null) { results.Add(new Outcome(l.Id, name, false, error)); continue; }
                if (!answers.TryGetValue(reference, out var a)) { results.Add(new Outcome(l.Id, name, false, "SivaCom did not answer for this lead.")); continue; }
                if (!a.Ok) { results.Add(new Outcome(l.Id, name, false, a.Error ?? "SivaCom refused the message.")); continue; }

                sentToday++;
                var now = DateTime.UtcNow;
                l.LastContactDate = now;
                l.FollowUpDate = Rules.Today().AddDays(3);
                if (l.Status == "New") l.Status = "Contacted";
                db.Activities.Add(new Activity
                {
                    AccountId = l.AccountId, LeadId = l.Id, Type = "WhatsApp", Date = now,
                    Subject = $"{SentSubject} ({l.Product!.Name})", Notes = $"{l.Product.Code} marketing template to +91 {mobile} via SivaCom. Message id {a.MessageId}"
                });
                results.Add(new Outcome(l.Id, name, true, "Sent"));
            }
            await db.SaveChangesAsync();
        }

        foreach (var id in ids.Where(i => leads.All(l => l.Id != i))) results.Add(new Outcome(id, $"Lead {id}", false, "Lead not found."));
        return Ok(new { sent = results.Count(x => x.Ok), failed = results.Count(x => !x.Ok), sentToday, dailyLimit = DailyLimit, results });
    }

    /// <summary>Template values can't contain line breaks, tabs or runs of spaces; at most 60 characters.</summary>
    static string BusinessName(string name)
    {
        var text = Regex.Replace(name, @"[\r\n\t]+|\s{2,}", " ").Trim();
        return text.Length > 60 ? text[..60] : text;
    }

    record Answer(bool Ok, string? MessageId, string? Error);

    /// <summary>
    /// POST /api/v1/messages/marketing, signed as SivaCom requires (docs/API.md in SivaCom):
    /// canonical = METHOD \n PATH_AND_QUERY \n TIMESTAMP \n NONCE \n hex(SHA-256(body)); signature = base64(HMAC-SHA256(secret, canonical)).
    /// Returns each item's answer by clientReference, or one readable reason the whole batch failed.
    /// </summary>
    async Task<(Dictionary<string, Answer> Answers, string? Error)> QueueInSivaCom(object items)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new { items }, JsonSerializerOptions.Web);
        var timestamp = DateTimeOffset.UtcNow.ToString("O");
        var nonce = Guid.NewGuid().ToString("N");
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(SivaCom["BaseUrl"]!.Trim().TrimEnd('/') + "/"), "api/v1/messages/marketing"))
        {
            Content = new ByteArrayContent(json)
        };
        req.Content.Headers.ContentType = new("application/json");
        var canonical = string.Join('\n', "POST", req.RequestUri!.PathAndQuery, timestamp, nonce, Convert.ToHexStringLower(SHA256.HashData(json)));
        req.Headers.Add("X-SivaCom-Client", SivaCom["ClientId"]!.Trim());
        req.Headers.Add("X-SivaCom-Key-Id", SivaCom["KeyId"]!.Trim());
        req.Headers.Add("X-SivaCom-Timestamp", timestamp);
        req.Headers.Add("X-SivaCom-Nonce", nonce);
        req.Headers.Add("X-SivaCom-Signature", Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(SivaCom["Secret"]!.Trim()), Encoding.UTF8.GetBytes(canonical))));

        var client = http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        try
        {
            using var res = await client.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            JsonElement root;
            try { root = JsonDocument.Parse(body).RootElement; }
            catch (JsonException)
            {
                log.LogWarning("SivaCom answered {Status} with a body that is not JSON. Is SivaCom:BaseUrl really SivaCom?", (int)res.StatusCode);
                return ([], "The messaging service gave an unexpected answer. Check SivaCom:BaseUrl on the server.");
            }

            string? Str(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

            if ((int)res.StatusCode == 401)
            {
                log.LogWarning("SivaCom refused the signature (401). Compare SivaCom:ClientId, KeyId and Secret with the CRM's entry in SivaCom's Applications.");
                return ([], "The messaging service refused the CRM's key. Check SivaCom:ClientId, KeyId and Secret on the server.");
            }
            if (!res.IsSuccessStatusCode || !root.TryGetProperty("results", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                var why = Str(root, "message") ?? Str(root, "status") ?? $"HTTP {(int)res.StatusCode}";
                log.LogWarning("SivaCom refused the marketing batch: {Status} {Why}", (int)res.StatusCode, why);
                return ([], $"The messaging service refused the messages: {why}");
            }

            var answers = new Dictionary<string, Answer>();
            foreach (var item in list.EnumerateArray())
            {
                var reference = Str(item, "clientReference");
                if (reference is null) continue;
                var ok = item.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
                answers[reference] = new Answer(ok, Str(item, "messageId"), Str(item, "message") ?? Str(item, "error") ?? Str(item, "status"));
            }
            return (answers, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning(ex, "Could not reach SivaCom at {BaseUrl}", SivaCom["BaseUrl"]);
            return ([], "Could not reach the messaging service. Check that SivaCom is running and SivaCom:BaseUrl is right.");
        }
    }
}
