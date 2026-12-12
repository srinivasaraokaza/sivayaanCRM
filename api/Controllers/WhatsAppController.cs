using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SivayaanCrm.Api.Data;
using SivayaanCrm.Api.Models;

namespace SivayaanCrm.Api.Controllers;

/// <summary>
/// WhatsApp QR codes for field visits and flyers, and WhatsApp consent.
/// A QR code opens a WhatsApp chat with the business number and a ready message ending in "Ref: L123" (the lead id) or
/// "Ref: FLYER-HMS" (a printed flyer). When the facility taps Send, the WhatsApp agent can post the message to
/// /api/whatsapp/inbound, which marks the lead as scanned and records consent when they reply YES (or withdraws it on STOP).
/// </summary>
[ApiController, Route("api/whatsapp")]
public class WhatsAppController(CrmDb db, IConfiguration config) : ControllerBase
{
    public const string NumberKey = "WhatsAppNumber";
    static readonly Regex RefRx = new(@"Ref:\s*(?:L(?<lead>\d+)|FLYER-(?<code>[A-Za-z0-9_-]+))", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly string[] YesWords = ["YES", "Y", "OK", "OKAY", "HAAN", "HA", "AVUNU", "SARE"];
    static readonly string[] StopWords = ["STOP", "UNSUBSCRIBE", "NO MORE", "DONT MESSAGE", "DON'T MESSAGE"];

    /// <summary>The business WhatsApp number in wa.me form (country code + number, digits only), or null if it isn't valid.
    /// Business numbers can be landlines, so any 10-digit Indian number is accepted and gets the 91 country code.</summary>
    public static string? WaNumber(string? input)
    {
        var raw = (input ?? "").Trim();
        var d = Regex.Replace(raw, @"\D", "");
        if (d.StartsWith("00")) d = d[2..];
        if (d.Length == 10) return "91" + d;
        if (d.Length == 11 && d.StartsWith('0')) return "91" + d[1..];
        if (d.Length == 12 && d.StartsWith("91")) return d;
        return raw.StartsWith('+') && d.Length is >= 11 and <= 15 ? d : null;
    }

    public static string LeadMessage(string product, int leadId) => $"Hi Sivayaan, please show me the {product} demo. Ref: L{leadId}";
    public static string FlyerMessage(string product, string code) => $"Hi Sivayaan, please send me details about {product}. Ref: FLYER-{code.ToUpperInvariant()}";
    static string Link(string number, string text) => $"https://wa.me/{number}?text={Uri.EscapeDataString(text)}";

    async Task<string?> BusinessNumber() => (await db.Settings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == NumberKey))?.Value;

    // ---------- Settings ----------

    [HttpGet("settings")]
    public async Task<object> GetSettings() => new
    {
        number = await BusinessNumber(),
        // The agent's webhook only works once WhatsApp:InboundKey is set in configuration.
        inboundConfigured = !string.IsNullOrEmpty(config["WhatsApp:InboundKey"])
    };

    public record SettingsRequest(string? Number);

    [HttpPut("settings")]
    public async Task<IActionResult> SaveSettings(SettingsRequest r)
    {
        string? number = null;
        if (!string.IsNullOrWhiteSpace(r.Number))
        {
            number = WaNumber(r.Number);
            if (number is null) return BadRequest("Enter the WhatsApp business number with country code, e.g. +91 98765 43210.");
        }
        var s = await db.Settings.FindAsync(NumberKey);
        if (s is null) db.Settings.Add(new Setting { Key = NumberKey, Value = number });
        else s.Value = number;
        await db.SaveChangesAsync();
        return Ok(new { number });
    }

    // ---------- QR codes ----------

    /// <summary>The WhatsApp link to show as a QR code during a visit to this lead's facility.</summary>
    [HttpGet("lead/{id:int}/qr")]
    public async Task<IActionResult> LeadQr(int id)
    {
        var l = await db.Leads.AsNoTracking().Include(x => x.Account).Include(x => x.Product).FirstOrDefaultAsync(x => x.Id == id);
        if (l is null) return NotFound();
        var number = await BusinessNumber();
        var text = LeadMessage(l.Product!.Name, l.Id);
        return Ok(new
        {
            configured = number is not null, number, text, link = number is null ? null : Link(number, text),
            leadId = l.Id, l.AccountId, account = l.Account!.Name, product = l.Product.Name, l.Status, l.QrScannedAt, l.WhatsAppConsentAt, l.ConsentSource
        });
    }

    /// <summary>The WhatsApp link for a product's printed flyer. New chats from it create a lead if the number isn't known.</summary>
    [HttpGet("flyer/{productId:int}")]
    public async Task<IActionResult> FlyerQr(int productId)
    {
        var p = await db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId);
        if (p is null) return NotFound();
        var number = await BusinessNumber();
        var text = FlyerMessage(p.Name, p.Code);
        return Ok(new { configured = number is not null, number, text, link = number is null ? null : Link(number, text), product = p.Name, p.Code });
    }

    public record ScannedRequest(string? Note);

    /// <summary>The salesperson saw the message arrive: mark the lead as scanned (used when the agent isn't posting to /inbound).</summary>
    [HttpPost("lead/{id:int}/scanned")]
    public async Task<IActionResult> Scanned(int id, ScannedRequest? r)
    {
        var l = await db.Leads.Include(x => x.Product).FirstOrDefaultAsync(x => x.Id == id);
        if (l is null) return NotFound();
        MarkScanned(l, string.IsNullOrWhiteSpace(r?.Note) ? "Confirmed by salesperson at the visit" : r.Note.Trim());
        await db.SaveChangesAsync();
        return Ok(new { l.Id, l.Status, l.QrScannedAt, l.FollowUpDate, l.NextAction });
    }

    public record ConsentRequest(bool Granted, string? Source);

    /// <summary>Record (or withdraw) the facility's consent to receive WhatsApp updates.</summary>
    [HttpPost("lead/{id:int}/consent")]
    public async Task<IActionResult> Consent(int id, ConsentRequest r)
    {
        var l = await db.Leads.Include(x => x.Product).FirstOrDefaultAsync(x => x.Id == id);
        if (l is null) return NotFound();
        SetConsent(l, r.Granted, string.IsNullOrWhiteSpace(r.Source) ? (r.Granted ? "Agreed (recorded by salesperson)" : "Withdrawn (recorded by salesperson)") : r.Source.Trim());
        await db.SaveChangesAsync();
        return Ok(new { l.Id, l.WhatsAppConsentAt, l.ConsentSource });
    }

    // ---------- Webhook for the WhatsApp agent ----------

    public record InboundMessage(string From, string? Text, string? Name);

    /// <summary>
    /// Called by the WhatsApp agent for each incoming message, with header X-Api-Key = WhatsApp:InboundKey from configuration.
    /// Matches the message to a lead by its "Ref:" code or the sender's mobile number, creates a lead for unknown senders who
    /// scanned a flyer, marks QR scans, and records consent on YES / withdraws it on STOP.
    /// </summary>
    [AllowAnonymous, HttpPost("inbound")]
    public async Task<IActionResult> Inbound(InboundMessage m)
    {
        var key = config["WhatsApp:InboundKey"];
        if (string.IsNullOrEmpty(key)) return NotFound();
        var given = Request.Headers["X-Api-Key"].ToString();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(key))) return Unauthorized();

        var text = (m.Text ?? "").Trim();
        var mobile = ReachController.Mobile(m.From);
        var match = RefRx.Match(text);
        var flyerCode = match.Groups["code"].Success ? match.Groups["code"].Value.ToUpperInvariant() : null;
        var now = DateTime.UtcNow;

        Lead? lead = null;
        if (match.Groups["lead"].Success && int.TryParse(match.Groups["lead"].Value, out var leadId))
            lead = await db.Leads.Include(x => x.Account).ThenInclude(a => a!.Contacts).Include(x => x.Product).FirstOrDefaultAsync(x => x.Id == leadId);

        if (lead is null && mobile is not null)
        {
            // Known sender: an open lead whose facility or contact has this mobile (the flyer's product first).
            var open = await db.Leads.Include(x => x.Account).ThenInclude(a => a!.Contacts).Include(x => x.Product)
                .Where(x => !x.Converted).ToListAsync();
            lead = open.Where(x => ReachController.Mobile(x.Account!.Phone) == mobile || x.Account.Contacts.Any(c => ReachController.Mobile(c.Phone) == mobile))
                .OrderByDescending(x => flyerCode != null && x.Product!.Code == flyerCode)
                .ThenByDescending(x => x.Status != "Unqualified")
                .FirstOrDefault();
        }

        var created = false;
        if (lead is null && flyerCode is not null)
        {
            // New contact from a printed flyer: create the facility and a lead so the salesperson can follow up.
            var product = await db.Products.FirstOrDefaultAsync(p => p.Code == flyerCode);
            if (product is not null)
            {
                var account = new Account
                {
                    Id = Rules.NewAccountId(), Name = string.IsNullOrWhiteSpace(m.Name) ? $"WhatsApp +{WaNumber(m.From) ?? m.From}" : m.Name.Trim(),
                    Industry = product.Industry, Phone = mobile ?? m.From
                };
                lead = new Lead
                {
                    Account = account, AccountId = account.Id, ProductId = product.Id, Product = product, Source = "WhatsApp", Status = "New", Priority = "High",
                    Notes = "Started a WhatsApp chat from the printed flyer QR code."
                };
                db.Accounts.Add(account);
                db.Leads.Add(lead);
                created = true;
            }
        }

        if (lead is null) return Ok(new { matched = false });

        // Keep the sender's mobile so the lead shows up under Digital reach.
        if (mobile is not null && lead.Account is { } acc && ReachController.Mobile(acc.Phone) != mobile && !acc.Contacts.Any(c => ReachController.Mobile(c.Phone) == mobile))
        {
            if (ReachController.Mobile(acc.Phone) is null && string.IsNullOrWhiteSpace(acc.Phone)) acc.Phone = mobile;
            else db.Contacts.Add(new Contact { AccountId = acc.Id, Name = string.IsNullOrWhiteSpace(m.Name) ? "WhatsApp contact" : m.Name.Trim(), Phone = mobile });
        }

        var word = text.TrimEnd('.', '!', ' ').ToUpperInvariant();
        string action;
        if (YesWords.Contains(word)) { SetConsent(lead, true, "Replied YES on WhatsApp"); action = "consent"; }
        else if (StopWords.Contains(word)) { SetConsent(lead, false, "Replied STOP on WhatsApp"); action = "consent-withdrawn"; }
        else if (match.Success) { MarkScanned(lead, flyerCode is null ? "Sent the visit QR message" : "Sent the flyer QR message"); action = "scanned"; }
        else
        {
            lead.LastContactDate = now;
            db.Activities.Add(new Activity
            {
                AccountId = lead.AccountId, LeadId = created ? null : lead.Id, Type = "WhatsApp", Date = now,
                Subject = $"WhatsApp message received ({lead.Product!.Name})", Notes = text.Length > 1000 ? text[..1000] : text
            });
            action = "message";
        }

        await db.SaveChangesAsync();
        return Ok(new { matched = true, created, leadId = lead.Id, accountId = lead.AccountId, action, consent = lead.WhatsAppConsentAt != null });
    }

    // ---------- Shared rules ----------

    /// <summary>The facility opened the chat from a QR code: move the lead on and plan the next step.</summary>
    void MarkScanned(Lead l, string how)
    {
        var now = DateTime.UtcNow;
        var first = l.QrScannedAt is null;
        l.QrScannedAt ??= now;
        l.LastContactDate = now;
        if (!l.Converted)
        {
            if (l.Status is "New" or "Unqualified") l.Status = "Contacted";
            if (first)
            {
                l.NextAction = "Send the demo video and free-trial link, then book a demo";
                var soon = Rules.Today().AddDays(2);
                if (l.FollowUpDate is null || l.FollowUpDate > soon) l.FollowUpDate = soon;
            }
        }
        db.Activities.Add(new Activity
        {
            AccountId = l.AccountId, LeadId = l.Id == 0 ? null : l.Id, Type = "WhatsApp", Date = now,
            Subject = $"QR scanned: WhatsApp chat started ({l.Product?.Name})", Notes = how
        });
    }

    void SetConsent(Lead l, bool granted, string source)
    {
        var now = DateTime.UtcNow;
        l.WhatsAppConsentAt = granted ? now : null;
        l.ConsentSource = source;
        l.LastContactDate = now;
        db.Activities.Add(new Activity
        {
            AccountId = l.AccountId, LeadId = l.Id == 0 ? null : l.Id, Type = "WhatsApp", Date = now,
            Subject = granted ? $"WhatsApp consent given ({l.Product?.Name})" : $"WhatsApp consent withdrawn ({l.Product?.Name})", Notes = source
        });
    }
}
