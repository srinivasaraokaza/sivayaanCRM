import { Link } from 'react-router-dom'
import { api, dateStr } from '../api'
import { Badge, ErrorBox, Modal, ProductTag, SortTh, sortRows, useLoad, useSort } from '../ui.jsx'

/** A report number you can click to see the records behind it. Zero stays plain text. */
export function Num({ v, onOpen }) {
  if (!v) return <span className="muted">0</span>
  return <button type="button" className="numbtn" onClick={onOpen} title="Show the facilities behind this number">{v}</button>
}

/** The facilities / visits behind one report number. metric: visits, facilities, qualified, unqualified or an outcome code. */
export function DrillModal({ drill, productId, onClose }) {
  const { data, error } = useLoad(
    () => api.visitDetails({ metric: drill.metric, from: drill.from, to: drill.to, productId }),
    [drill.metric, drill.from, drill.to, productId],
  )
  const each = drill.metric === 'visits'
  const [sort, onSort] = useSort()
  const th = (k, label) => <SortTh k={k} sort={sort} onSort={onSort}>{label}</SortTh>
  const rows = sortRows(data?.items, sort, {
    account: (r) => r.account, visit: (r) => r.visitedOn, notes: (r) => r.notes, contact: (r) => r.contact,
    lead: (r) => (r.converted ? 'Converted' : r.leadStatus), followUpDate: (r) => r.followUpDate,
  })
  return (
    <Modal title={`${drill.label} — ${drill.period}`} onClose={onClose} wide>
      <ErrorBox error={error} />
      {!data && !error && <p className="muted">Loading…</p>}
      {data && (
        <>
          <p className="muted" style={{ marginTop: 0 }}>
            {each ? `${data.total} visit${data.total === 1 ? '' : 's'}` : `${data.total} facilit${data.total === 1 ? 'y' : 'ies'}`}
            {!each && ' · each shown with its latest visit in this period'}
          </p>
          <div className="tbl-wrap" style={{ maxHeight: '60vh', overflow: 'auto' }}>
            <table>
              <thead><tr>{th('account', 'Business')}{th('visit', 'Visit')}{th('notes', 'Notes')}{th('contact', 'Contact')}{th('lead', 'Lead')}{th('followUpDate', 'Follow-up')}</tr></thead>
              <tbody>
                {rows.map((r, i) => (
                  <tr key={`${r.accountId}-${i}`}>
                    <td>
                      <Link to={`/accounts/${r.accountId}`} onClick={onClose}>{r.account}</Link>
                      <div className="muted">{[r.category, r.area].filter(Boolean).join(' · ')}</div>
                      {r.product && <ProductTag name={r.product} />}
                    </td>
                    <td>
                      <b>{r.outcomeLabel}</b>
                      <div className="muted">{dateStr(r.visitedOn)}</div>
                      {!each && r.visitCount > 1 && <div className="muted" title={r.history}>{r.visitCount} visits: {r.history}</div>}
                    </td>
                    <td>{r.notes ? r.notes : <span className="muted">—</span>}</td>
                    <td>{r.contact ?? <span className="muted">—</span>}<div className="muted">{r.phone}</div></td>
                    <td>{r.converted ? <Badge v="Converted" /> : <Badge v={r.leadStatus} />}</td>
                    <td>{dateStr(r.followUpDate)}</td>
                  </tr>
                ))}
                {data.items.length === 0 && <tr><td colSpan="6" className="muted">Nothing to show.</td></tr>}
              </tbody>
            </table>
          </div>
          {data.total > data.items.length && <p className="muted">Showing the first {data.items.length} of {data.total}.</p>}
        </>
      )}
      <div className="actions"><button type="button" onClick={onClose}>Close</button></div>
    </Modal>
  )
}
