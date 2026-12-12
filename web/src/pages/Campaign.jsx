import { useEffect, useState } from 'react'
import { api, dateStr } from '../api'
import { useProduct } from '../product.jsx'
import { SortTh, sortRows, useSort } from '../ui.jsx'

// Server dates are date-only values like 2026-12-02T00:00:00; take the date part as-is (no timezone conversion).
const iso = (d) => String(d).slice(0, 10)
const daysBetween = (a, b) => Math.round((new Date(b + 'T00:00:00Z') - new Date(a + 'T00:00:00Z')) / 86400000)

export default function Campaign() {
  const { meta, productId } = useProduct()
  const [sort, onSort] = useSort({ key: 'date', dir: 'asc' })
  const [info, setInfo] = useState(null)
  const [error, setError] = useState('')
  const [msg, setMsg] = useState('')
  const [start, setStart] = useState('')
  const [leave, setLeave] = useState({ from: '', to: '', all: true })

  const load = () => api.campaign().then((i) => {
    setInfo(i); setStart(iso(i.startDate))
    setLeave((l) => l.from ? l : { ...l, from: iso(i.today), to: iso(i.today) })
  }, (e) => setError(e.message))
  useEffect(() => { load() }, [])

  const run = async (fn) => {
    setError(''); setMsg('')
    try { setMsg(await fn()); await load() } catch (e) { setError(e.message) }
  }

  if (!info) return <p className="muted">{error || 'Loading…'}</p>
  const leaveDays = leave.from && leave.to ? daysBetween(leave.from, leave.to) + 1 : 0

  return (
    <>
      <div className="head"><h2>Campaign plan</h2></div>
      {error && <div className="err">{error}</div>}
      {msg && <div className="ok">{msg}</div>}

      <div className="grid2">
        <div className="panel">
          <h3>Marketing start date</h3>
          <p className="muted">
            {info.started ? `The campaign started on ${dateStr(info.startDate)}.` : `The campaign starts on ${dateStr(info.startDate)}, in ${info.daysToStart} day${info.daysToStart === 1 ? '' : 's'}.`}
            {' '}Leads nobody has worked on yet ({info.notStarted}) are planned from this date: Critical on the start day, High +3 days, Medium +7, Low +14.
          </p>
          <div className="row">
            <input type="date" value={start} onChange={(e) => setStart(e.target.value)} />
            <button className="primary" disabled={!start || start === iso(info.startDate)}
              onClick={() => run(async () => { const r = await api.setCampaignStart(start); return `Start date set to ${dateStr(r.startDate)}; ${r.moved} planned follow-up${r.moved === 1 ? '' : 's'} moved.` })}>
              Update start date
            </button>
          </div>
          <button onClick={() => {
            if (!window.confirm('Restart the plan from today? Unworked leads are re-planned by priority and overdue follow-ups move to today.')) return
            run(async () => { const r = await api.resetCampaign(); return `Plan restarted from ${dateStr(r.startDate)}: ${r.replanned} unworked leads re-planned, ${r.overdueMoved} overdue follow-ups moved to today.` })
          }}>Restart plan from today</button>
          <p className="muted">Changing the start date moves the plan of leads that have not been worked yet by the same number of days. Leads already visited or contacted keep their dates.</p>
        </div>

        <div className="panel">
          <h3>Engineer on leave? Reschedule follow-ups</h3>
          <p className="muted">Pushes every planned follow-up dated on or after the first day of leave out by the number of leave days.</p>
          <div className="row">
            <label>Leave from <input type="date" value={leave.from} onChange={(e) => setLeave({ ...leave, from: e.target.value, to: leave.to < e.target.value ? e.target.value : leave.to })} /></label>
            <label>Leave to <input type="date" min={leave.from} value={leave.to} onChange={(e) => setLeave({ ...leave, to: e.target.value })} /></label>
          </div>
          <label className="check"><input type="checkbox" checked={leave.all} onChange={(e) => setLeave({ ...leave, all: e.target.checked })} /> All products{!leave.all && ` (only ${meta.products.find((p) => String(p.id) === String(productId))?.name ?? 'the selected product'})`}</label>
          <button className="primary" disabled={leaveDays < 1 || (!leave.all && !productId)}
            onClick={() => run(async () => {
              const r = await api.postponeFollowUps({ fromDate: leave.from, days: leaveDays, productId: leave.all ? null : Number(productId) })
              return `${r.moved} follow-up${r.moved === 1 ? '' : 's'} moved by ${leaveDays} day${leaveDays === 1 ? '' : 's'}.`
            })}>
            Move follow-ups by {Math.max(leaveDays, 0)} day{leaveDays === 1 ? '' : 's'}
          </button>
          <p className="muted">To change one lead only, edit its follow-up date on the Leads page.</p>
        </div>
      </div>

      <div className="panel">
        <h3>Planned follow-ups by date</h3>
        {info.overdue > 0 && <p className="muted">{info.overdue} follow-up{info.overdue === 1 ? ' is' : 's are'} overdue (before today).</p>}
        {info.upcoming.length === 0 ? <p className="muted">Nothing planned from today onwards.</p> : (
          <table>
            <thead><tr><SortTh k="date" sort={sort} onSort={onSort}>Date</SortTh><SortTh k="count" sort={sort} onSort={onSort}>Follow-ups planned</SortTh></tr></thead>
            <tbody>{sortRows(info.upcoming, sort, { date: (u) => iso(u.date), count: (u) => u.count }).map((u) => <tr key={u.date}><td>{dateStr(u.date)}{iso(u.date) === iso(info.today) ? ' (today)' : ''}</td><td>{u.count}</td></tr>)}</tbody>
          </table>
        )}
      </div>
    </>
  )
}
