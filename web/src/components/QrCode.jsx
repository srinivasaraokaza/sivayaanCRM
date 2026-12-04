import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import QRCode from 'qrcode'
import { api, dateStr } from '../api'
import { ErrorBox, Modal, useLoad } from '../ui.jsx'

/** A scannable QR code for a link, drawn in the browser (nothing is sent to a QR service). */
export function QrImage({ link, size = 260, fileName }) {
  const [img, setImg] = useState({ key: null, src: null })
  const key = link ? `${size}|${link}` : null
  useEffect(() => {
    if (!key) return undefined
    let live = true
    QRCode.toDataURL(link, { width: size, margin: 2, errorCorrectionLevel: 'M' })
      .then((url) => live && setImg({ key, src: url }), () => live && setImg({ key, src: null }))
    return () => { live = false }
  }, [key, link, size])
  const src = img.key === key ? img.src : null
  if (!src) return <div className="qr-box muted">Preparing QR code…</div>
  return (
    <div className="qr-box">
      <img src={src} width={size} height={size} alt="WhatsApp QR code" />
      {fileName && <div><a className="btn" href={src} download={fileName}>Download QR (PNG)</a></div>}
    </div>
  )
}

const NotConfigured = () => (
  <p className="err">
    Set your WhatsApp business number first: <Link to="/products">Products page → WhatsApp settings</Link>.
  </p>
)

function CopyLink({ link }) {
  const [copied, setCopied] = useState(false)
  const copy = async () => {
    try { await navigator.clipboard.writeText(link); setCopied(true); setTimeout(() => setCopied(false), 1500) } catch { /* clipboard unavailable */ }
  }
  return <button type="button" className="sm" onClick={copy}>{copied ? 'Copied' : 'Copy link'}</button>
}

/**
 * Shown on the salesperson's phone at a visit: the facility scans it, WhatsApp opens with a ready message
 * ("… Ref: L123") and they tap Send. That message starts the chat, so the agent can reply and ask for consent.
 */
export function LeadQrModal({ leadId, onClose, onChanged }) {
  const { data, error, reload } = useLoad(() => api.leadQr(leadId), [leadId])
  const [err, setErr] = useState(null)
  const [busy, setBusy] = useState(false)

  const act = async (fn) => {
    setBusy(true)
    try { await fn(); setErr(null); reload(); onChanged?.() } catch (x) { setErr(x.message) } finally { setBusy(false) }
  }

  return (
    <Modal title={data ? `WhatsApp QR — ${data.account}` : 'WhatsApp QR'} onClose={onClose}>
      <ErrorBox error={err || error} />
      {data && !data.configured && <NotConfigured />}
      {data?.configured && (
        <>
          <p className="muted" style={{ marginTop: 0 }}>
            Ask the doctor or receptionist to scan this with their phone camera. WhatsApp opens with a message ready — they just tap <b>Send</b>.
            Check it arrives before you leave.
          </p>
          <QrImage link={data.link} />
          <p className="muted qr-text">“{data.text}”</p>
        </>
      )}
      {data && (
        <div className="qr-status">
          <div>QR scanned: {data.qrScannedAt ? <b className="qr-ok">{dateStr(data.qrScannedAt)}</b> : <span className="muted">not yet</span>}</div>
          <div>
            WhatsApp consent: {data.whatsAppConsentAt
              ? <b className="qr-ok">given {dateStr(data.whatsAppConsentAt)}</b>
              : <span className="muted">{data.consentSource ?? 'not given'}</span>}
            {data.whatsAppConsentAt && data.consentSource && <span className="muted"> · {data.consentSource}</span>}
          </div>
        </div>
      )}
      {data && (
        <div className="actions" style={{ flexWrap: 'wrap' }}>
          {data.configured && <CopyLink link={data.link} />}
          {!data.qrScannedAt && (
            <button className="sm primary" disabled={busy} onClick={() => act(() => api.markQrScanned(leadId))}
              title="Use this if the WhatsApp agent isn't connected to the CRM yet">They sent it — mark scanned</button>
          )}
          {data.whatsAppConsentAt
            ? <button className="sm" disabled={busy} onClick={() => act(() => api.setWhatsAppConsent(leadId, { granted: false }))}>Withdraw consent</button>
            : <button className="sm" disabled={busy} onClick={() => act(() => api.setWhatsAppConsent(leadId, { granted: true, source: 'Agreed at the visit (recorded by salesperson)' }))}
              title="They agreed to receive WhatsApp updates">They agreed to updates</button>}
          <button type="button" onClick={onClose}>Close</button>
        </div>
      )}
    </Modal>
  )
}

/** The QR code to print on a product's flyer. Chats from unknown numbers become new leads (via the agent webhook). */
export function FlyerQrModal({ product, onClose }) {
  const { data, error } = useLoad(() => api.flyerQr(product.id), [product.id])
  return (
    <Modal title={`Flyer QR — ${product.name}`} onClose={onClose}>
      <ErrorBox error={error} />
      {data && !data.configured && <NotConfigured />}
      {data?.configured && (
        <>
          <p className="muted" style={{ marginTop: 0 }}>Print this on the {product.name} flyer. Scanning it opens WhatsApp with this message:</p>
          <QrImage link={data.link} size={320} fileName={`whatsapp-qr-${data.code.toLowerCase()}.png`} />
          <p className="muted qr-text">“{data.text}”</p>
        </>
      )}
      <div className="actions">
        {data?.configured && <CopyLink link={data.link} />}
        <button type="button" onClick={onClose}>Close</button>
      </div>
    </Modal>
  )
}

/** Small markers for lists: QR scanned / WhatsApp consent. */
export const WaFlags = ({ qrScannedAt, whatsAppConsentAt }) => (
  <>
    {qrScannedAt && <span className="flag" title={`QR scanned ${dateStr(qrScannedAt)}`}>QR scanned</span>}
    {whatsAppConsentAt && <span className="flag good" title={`WhatsApp consent ${dateStr(whatsAppConsentAt)}`}>WA consent</span>}
  </>
)

/** Products page panel: the WhatsApp business number every QR code points to. */
export function WhatsAppSettings() {
  const { data, error, reload } = useLoad(() => api.whatsappSettings(), [])
  const [number, setNumber] = useState(null)
  const [msg, setMsg] = useState(null)
  const [err, setErr] = useState(null)
  const value = number ?? (data?.number ? `+${data.number}` : '')
  const save = async (e) => {
    e.preventDefault()
    try { await api.saveWhatsappSettings({ number: value }); setErr(null); setMsg('Saved.'); setNumber(null); reload() } catch (x) { setErr(x.message); setMsg(null) }
  }
  return (
    <div className="panel" style={{ marginBottom: 16 }}>
      <h3 style={{ marginTop: 0 }}>WhatsApp settings</h3>
      <ErrorBox error={err || error} />
      <form className="form row" onSubmit={save} style={{ alignItems: 'flex-end' }}>
        <label style={{ flex: 1 }}>WhatsApp business number (the number your WhatsApp agent runs on)
          <input value={value} onChange={(e) => { setNumber(e.target.value); setMsg(null) }} placeholder="+91 98765 43210" />
        </label>
        <div style={{ marginBottom: 10 }}><button className="primary">Save</button> {msg && <span className="muted">{msg}</span>}</div>
      </form>
      <p className="muted" style={{ margin: 0 }}>
        Every QR code opens a chat with this number. Use <b>Flyer QR</b> below to print a product's flyer code; use <b>Show QR</b> on a lead during a visit.
        {data && (data.inboundConfigured
          ? ' The agent webhook is on: scans and YES/STOP replies are recorded automatically.'
          : ' The agent webhook is off (set WhatsApp:InboundKey on the server); until then, mark scans and consent by hand.')}
      </p>
    </div>
  )
}
