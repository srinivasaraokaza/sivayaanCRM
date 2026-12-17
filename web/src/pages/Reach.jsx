import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, dateStr } from '../api'
import { Badge, ErrorBox, Pager, ProductTag, SortTh, useDebounced, useLoad, useSort } from '../ui.jsx'
import { useProduct } from '../product.jsx'
import { waLink } from '../util.js'
import { LeadQrModal, WaFlags } from '../components/QrCode.jsx'

const PRIORITIES = ['Critical', 'High', 'Medium', 'Low']

const greeting = (r, who) => `Hello ${who || r.account}, this is Sivayaan Technologies. `
const whatsappText = (r) => `${greeting(r, r.whatsappContact)}We'd like to tell you how ${r.product} can help ${r.account}. Is this a good time to talk?`
const mailto = (r) => {
  const subject = `${r.product} for ${r.account} — Sivayaan Technologies`
  const body = `${greeting(r, r.emailContact)}\n\nWe'd like to tell you how ${r.product} can help ${r.account}.\n\nCould we arrange a short call or visit?\n\nRegards,\nSivayaan Technologies`
  return `mailto:${r.email}?subject=${encodeURIComponent(subject)}&body=${encodeURIComponent(body)}`
}

/** Open leads you can reach digitally: WhatsApp (mobile numbers) in one tab, email addresses in the other. */
export default function Reach() {
  const { productId } = useProduct()
  const [channel, setChannel] = useState('whatsapp')
  const [q, setQ] = useState('')
  const [priority, setPriority] = useState('')
  const [sentFilter, setSentFilter] = useState('')
  const [page, setPage] = useState(1)
  const [err, setErr] = useState(null)
  const [busy, setBusy] = useState(null)
  const [qr, setQr] = useState(null)
  const [sort, toggleSort] = useSort()
  const onSort = (k) => { toggleSort(k); setPage(1) }
  const th = (k, label) => <SortTh k={k} sort={sort} onSort={onSort}>{label}</SortTh>
  const search = useDebounced(q)
  const { data, error, loading, reload } = useLoad(
    () => api.reach({ channel, productId, search, priority, sent: sentFilter, page, pageSize: 25, sort: sort.key, dir: sort.dir }),
    [channel, productId, search, priority, sentFilter, page, sort.key, sort.dir],
  )
  const c = data?.counts
  const { data: cloud, reload: reloadCloud } = useLoad(() => api.cloudStatus(), [])
  const [notice, setNotice] = useState(null)

  // Send the approved WhatsApp template through SivaCom (no phone app involved).
  const sendCloud = async (rows) => {
    const names = rows.length === 1 ? rows[0].account : `${rows.length} leads`
    const again = rows.filter((r) => r.sentAt).length
    const extra = again ? `\n\n${again === 1 ? 'This one was' : `${again} of these were`} already messaged before.` : ''
    if (!window.confirm(`Send the WhatsApp marketing message to ${names} now?${extra}`)) return
    setBusy(rows.length === 1 ? rows[0].leadId : 'bulk'); setNotice(null)
    try {
      const res = await api.cloudSend(rows.map((r) => r.leadId))
      const failed = res.results.filter((x) => !x.ok)
      setNotice({ ok: res.sent, failed, left: res.dailyLimit - res.sentToday })
      setErr(null); reload(); reloadCloud()
    } catch (x) { setErr(x.message) } finally { setBusy(null) }
  }

  const sent = async (r) => {
    setBusy(r.leadId)
    try { await api.followedUp(r.leadId, { days: 3, channel: channel === 'email' ? 'Email' : 'WhatsApp' }); setErr(null); reload() } catch (x) { setErr(x.message) } finally { setBusy(null) }
  }

  const tab = (key, label, n) => (
    <button className={channel === key ? 'primary' : ''} onClick={() => { setChannel(key); setPage(1) }}>{label}{n != null ? ` (${n})` : ''}</button>
  )

  return (
    <>
      <div className="head"><h2>Digital reach</h2></div>
      <p className="muted">Open leads you can contact without visiting: by WhatsApp (needs a mobile number — landlines can't use WhatsApp) or by email.</p>
      <div className="tabs">
        {tab('whatsapp', 'WhatsApp', c?.whatsapp)}
        {tab('email', 'Email', c?.email)}
      </div>
      {c && (
        <p className="muted" style={{ marginTop: 0 }}>
          {c.total} open leads: {c.whatsapp} on WhatsApp ({c.messaged} {channel === 'email' ? 'emailed' : 'already messaged'}) · {c.email} by email · {c.both} on both · <b>{c.neither}</b> have neither
          {c.landlineOnly > 0 && ` (${c.landlineOnly} only have a landline)`} — those need a visit or a call.
        </p>
      )}
      <div className="filters">
        <input placeholder="Search business…" value={q} onChange={(e) => { setQ(e.target.value); setPage(1) }} />
        <select value={priority} onChange={(e) => { setPriority(e.target.value); setPage(1) }}>
          <option value="">Any priority</option>{PRIORITIES.map((p) => <option key={p}>{p}</option>)}
        </select>
        <select value={sentFilter} onChange={(e) => { setSentFilter(e.target.value); setPage(1) }}>
          <option value="">{channel === 'email' ? 'Emailed or not' : 'Messaged or not'}</option>
          <option value="no">Not messaged yet</option>
          <option value="yes">Already messaged</option>
        </select>
      </div>
      <ErrorBox error={error || err} />
      {channel === 'whatsapp' && cloud && !cloud.configured && (
        <p className="muted">Messages open in the WhatsApp app. To send from the business number instead, set the <code>SivaCom</code> section (BaseUrl, ClientId, KeyId, Secret) on the server.</p>
      )}
      {channel === 'whatsapp' && cloud?.configured && (
        <p className="muted">
          Sending from the business number through SivaCom, with each product's approved marketing template.
          Sent today: {cloud.sentToday} of {cloud.dailyLimit}.{' '}
          <button className="sm" disabled={busy != null || !data?.items.length} onClick={() => sendCloud(data.items)}>Send to all {data?.items.length ?? 0} on this page</button>
        </p>
      )}
      {notice && (
        <div className="panel" style={{ marginBottom: 10 }}>
          <b>{notice.ok} sent{notice.failed.length ? `, ${notice.failed.length} not sent` : ''}.</b> {notice.left} messages left today.
          {notice.failed.map((f) => <div key={f.leadId} className="muted">{f.account}: {f.message}</div>)}
        </div>
      )}
      <div className="tbl-wrap">
        <table>
          <thead>
            <tr>{th('account', 'Business')}{th('product', 'Product')}{th('priority', 'Priority')}{th('status', 'Status')}{th('sentAt', channel === 'email' ? 'Emailed' : 'WhatsApp sent')}{th('contact', channel === 'email' ? 'Email' : 'WhatsApp number')}{th('lastContactDate', 'Last contact')}{th('followUpDate', 'Follow-up')}<th /></tr>
          </thead>
          <tbody>
            {data?.items.map((r) => {
              const link = channel === 'whatsapp' ? waLink(r.whatsapp, whatsappText(r)) : null
              return (
                <tr key={r.leadId}>
                  <td><Link to={`/accounts/${r.accountId}`}>{r.account}</Link><div className="muted">{[r.category, r.landmark].filter(Boolean).join(' · ')}</div></td>
                  <td><ProductTag name={r.product} color={r.productColor} /></td>
                  <td><Badge v={r.priority} /></td>
                  <td><Badge v={r.status} /><div><WaFlags qrScannedAt={r.qrScannedAt} whatsAppConsentAt={r.whatsAppConsentAt} /></div></td>
                  <td>
                    {channel === 'email' ? r.email : `+91 ${r.whatsapp}`}
                    {(channel === 'email' ? r.emailContact : r.whatsappContact) && <div className="muted">{channel === 'email' ? r.emailContact : r.whatsappContact}</div>}
                  </td>
                  <td>
                    {r.sentAt
                      ? <><span className="badge Won" title={`${r.sentCount} time(s), last ${dateStr(r.sentAt)}`}>✓ Sent {dateStr(r.sentAt)}</span>{r.sentCount > 1 && <div className="muted">{r.sentCount} times</div>}</>
                      : <span className="muted">Not yet</span>}
                  </td>
                  <td>{r.lastContactDate ? dateStr(r.lastContactDate) : <span className="muted">never</span>}</td>
                  <td>{dateStr(r.followUpDate)}</td>
                  <td style={{ whiteSpace: 'nowrap' }}>
                    {channel === 'email'
                      ? <a className="btn wa" style={{ background: 'var(--brand)', borderColor: 'var(--brand)' }} href={mailto(r)}>Send email</a>
                      : cloud?.configured
                        ? <>
                            <button className="wa" disabled={busy != null} onClick={() => sendCloud([r])} title="Send the approved WhatsApp template from the business number">{r.sentAt ? 'Send again' : 'Send WhatsApp'}</button>{' '}
                            <a className="btn sm" href={link} target="_blank" rel="noopener noreferrer" title="Open a chat in the WhatsApp app instead">Chat</a>
                          </>
                        : <a className="btn wa" href={link} target="_blank" rel="noopener noreferrer">Message on WhatsApp</a>}{' '}
                    <button className="sm" onClick={() => setQr(r.leadId)} title="Show a WhatsApp QR code for this facility to scan">QR</button>{' '}
                    <button className="sm" disabled={busy === r.leadId} onClick={() => sent(r)} title="Log that you contacted them and schedule the next follow-up in 3 days">Mark sent</button>
                  </td>
                </tr>
              )
            })}
            {!loading && data?.items.length === 0 && (
              <tr><td colSpan="9" className="muted">
                {channel === 'email'
                  ? 'No lead has an email address yet. Add one on the account page (Edit) or a contact, enter it when you record a visit, or import a spreadsheet with an Email column.'
                  : 'No leads with a WhatsApp-capable mobile number match.'}
              </td></tr>
            )}
          </tbody>
        </table>
      </div>
      {data && <Pager page={page} pageSize={25} total={data.total} onPage={setPage} />}
      {qr && <LeadQrModal leadId={qr} onClose={() => setQr(null)} onChanged={reload} />}
    </>
  )
}
