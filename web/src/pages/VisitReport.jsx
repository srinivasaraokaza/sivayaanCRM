import { Fragment, useState } from 'react'
import { Link } from 'react-router-dom'
import { api, dateStr } from '../api'
import { Badge, ErrorBox, ProductTag, SortTh, sortRows, useLoad, useSort } from '../ui.jsx'
import { useProduct } from '../product.jsx'
import { DrillModal, Num } from '../components/VisitDrill.jsx'

const PERIODS = [['day', 'Day-wise (14 days)'], ['week', 'Weekly (8 weeks)'], ['month', 'Monthly (6 months)']]
// Every facility sits in exactly one group (by its latest visit), so the three groups add up to "Facilities visited".
const GROUPS = [['qualified', 'Qualified leads', 'qualified'], ['inProgress', 'In progress (not decided yet)', 'inprogress'], ['unqualified', 'Unqualified leads', 'unqualified']]
const groupOf = (o) => (o.status === 'Qualified' ? 'qualified' : o.status === 'Unqualified' ? 'unqualified' : 'inProgress')
const HOT = [['', 'All interested'], ['INTERESTED', 'Interested'], ['DEMO', 'Requested a demo'], ['QUOTE', 'Asked for pricing / quote']]

export default function VisitReport() {
  const { productId, product } = useProduct()
  const [period, setPeriod] = useState('day')
  const [hot, setHot] = useState('')
  const [drill, setDrill] = useState(null)
  const [sort, onSort] = useSort({ key: 'followUpDate', dir: 'asc' }) // soonest follow-up first
  const { data, error, loading } = useLoad(() => api.visitReport({ productId, period }), [productId, period])

  if (loading && !data) return <p className="muted">Loading…</p>
  if (error) return <ErrorBox error={error} />
  const s = data.summary
  const cols = [['Today', s.today], ['This week', s.week], ['This month', s.month], ['All time', s.total]]
  // A clickable number: opens the facilities behind it for that metric and date range.
  const cell = (label, metric, c, period, value) => <Num v={value} onOpen={() => setDrill({ label, metric, from: c.from, to: c.to, period })} />
  const hotRows = sortRows(data.interested.filter((r) => !hot || r.outcome === hot), sort, {
    account: (r) => r.account, product: (r) => r.product, visitedOn: (r) => r.visitedOn, contact: (r) => r.contact,
    lead: (r) => (r.converted ? 'Converted' : r.leadStatus), followUpDate: (r) => r.followUpDate,
  })
  const th = (key, label) => <SortTh k={key} sort={sort} onSort={onSort}>{label}</SortTh>

  return (
    <>
      <div className="head"><h2>Visit report{product ? ` — ${product.name}` : ' — all products'}</h2></div>
      <p className="muted">
        Everything your field engineers record with <b>Record visit</b>. Each facility is counted once per column, by its <b>latest visit</b> in that period,
        so <b>Qualified + In progress + Unqualified = Facilities visited</b>, and the outcomes under each group add up to that group.
        “Visits recorded” counts every visit, so it is higher when a place was visited more than once. Weeks start on Monday. Click any number to see what is behind it.
      </p>

      <div className="cards">
        <div className="card"><div className="n">{cell("Facilities visited", "facilities", s.total, "All time", s.total.facilities)}</div><div className="l">Facilities visited</div><div className="muted">{s.total.visits} visits in all</div></div>
        <div className="card"><div className="n">{cell("Qualified leads", "qualified", s.total, "All time", s.total.qualified)}</div><div className="l">Qualified leads</div></div>
        <div className="card"><div className="n">{cell("In progress", "inprogress", s.total, "All time", s.total.inProgress)}</div><div className="l">In progress</div></div>
        <div className="card"><div className="n">{cell("Unqualified leads", "unqualified", s.total, "All time", s.total.unqualified)}</div><div className="l">Unqualified leads</div></div>
        <div className="card"><div className="n">{cell("Interested", "INTERESTED", s.total, "All time", s.total.interested)}</div><div className="l">Interested</div></div>
        <div className="card"><div className="n">{cell("Requested a demo", "DEMO", s.total, "All time", s.total.demo)}</div><div className="l">Requested a demo</div></div>
      </div>

      <section className="panel" style={{ marginBottom: 14 }}>
        <h3>Summary</h3>
        <div className="tbl-wrap">
          <table>
            <thead><tr><th>Facilities</th>{cols.map(([l]) => <th key={l} className="num">{l}</th>)}</tr></thead>
            <tbody>
              <tr><td><b>Visits recorded</b></td>{cols.map(([l, c]) => <td key={l} className="num">{cell('Visits recorded', 'visits', c, l, c.visits)}</td>)}</tr>
              <tr><td><b>Facilities visited</b></td>{cols.map(([l, c]) => <td key={l} className="num">{cell('Facilities visited', 'facilities', c, l, c.facilities)}</td>)}</tr>
              {GROUPS.map(([key, label, metric]) => (
                <Fragment key={key}>
                  <tr className="grouprow">
                    <td><b>{label}</b></td>{cols.map(([l, c]) => <td key={l} className="num"><b>{cell(label, metric, c, l, c[key])}</b></td>)}
                  </tr>
                  {data.outcomes.filter((o) => groupOf(o) === key).map((o) => (
                    <tr key={o.code}>
                      <td style={{ paddingLeft: 28 }}>{o.label}</td>{cols.map(([l, c]) => <td key={l} className="num">{cell(o.label, o.code, c, l, c.outcomes[o.code]?.facilities)}</td>)}
                    </tr>
                  ))}
                </Fragment>
              ))}
              <tr className="totalrow">
                <td><b>Total facilities visited</b> <span className="muted">(= the three groups above)</span></td>
                {cols.map(([l, c]) => <td key={l} className="num"><b>{c.qualified + c.inProgress + c.unqualified}</b></td>)}
              </tr>
            </tbody>
          </table>
        </div>
      </section>

      <section className="panel" style={{ marginBottom: 14 }}>
        <div className="head" style={{ marginBottom: 10 }}>
          <h3 style={{ margin: 0 }}>Trend</h3>
          <div className="tabs" style={{ margin: 0 }}>
            {PERIODS.map(([k, l]) => <button key={k} className={period === k ? 'primary' : ''} onClick={() => setPeriod(k)}>{l}</button>)}
          </div>
        </div>
        <div className="tbl-wrap">
          <table>
            <thead>
              <tr><th>{period === 'day' ? 'Day' : period === 'week' ? 'Week' : 'Month'}</th><th className="num">Visits</th><th className="num">Facilities</th>
                <th className="num">Qualified</th><th className="num">In progress</th><th className="num">Unqualified</th><th className="num">Interested</th><th className="num">Demo</th><th className="num">Quote</th></tr>
            </thead>
            <tbody>
              {[...data.trend].reverse().map((t) => (
                <tr key={t.start}>
                  <td>{t.label}</td>
                  <td className="num">{cell('Visits recorded', 'visits', t.stats, t.label, t.stats.visits)}</td>
                  <td className="num">{cell('Facilities visited', 'facilities', t.stats, t.label, t.stats.facilities)}</td>
                  <td className="num">{cell('Qualified leads', 'qualified', t.stats, t.label, t.stats.qualified)}</td>
                  <td className="num">{cell('In progress', 'inprogress', t.stats, t.label, t.stats.inProgress)}</td>
                  <td className="num">{cell('Unqualified leads', 'unqualified', t.stats, t.label, t.stats.unqualified)}</td>
                  <td className="num">{cell('Expressed interest', 'INTERESTED', t.stats, t.label, t.stats.interested)}</td>
                  <td className="num">{cell('Requested a demo', 'DEMO', t.stats, t.label, t.stats.demo)}</td>
                  <td className="num">{cell('Asked for pricing / quote', 'QUOTE', t.stats, t.label, t.stats.quote)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      <section className="panel">
        <div className="head" style={{ marginBottom: 10 }}>
          <h3 style={{ margin: 0 }}>Facilities that showed interest ({hotRows.length})</h3>
          <div className="tabs" style={{ margin: 0 }}>
            {HOT.map(([k, l]) => <button key={k} className={hot === k ? 'primary' : ''} onClick={() => setHot(k)}>{l}</button>)}
          </div>
        </div>
        <p className="muted">By the latest visit to each facility. Click a column heading to sort. These are the ones to follow up, demo or quote.</p>
        <div className="tbl-wrap">
          <table>
            <thead><tr>{th('account', 'Business')}{th('product', 'Product')}{th('visitedOn', 'Latest visit')}{th('contact', 'Contact')}{th('lead', 'Lead')}{th('followUpDate', 'Follow-up')}</tr></thead>
            <tbody>
              {hotRows.map((r) => (
                <tr key={r.accountId}>
                  <td><Link to={`/accounts/${r.accountId}`}>{r.account}</Link><div className="muted">{[r.category, r.area].filter(Boolean).join(' · ')}</div></td>
                  <td>{r.product ? <ProductTag name={r.product} /> : <span className="muted">—</span>}</td>
                  <td><b>{r.outcomeLabel}</b><div className="muted">{dateStr(r.visitedOn)}</div></td>
                  <td>{r.contact ?? <span className="muted">—</span>}<div className="muted">{r.phone}</div></td>
                  <td>{r.converted ? <Badge v="Converted" /> : <Badge v={r.leadStatus} />}</td>
                  <td>{dateStr(r.followUpDate)}</td>
                </tr>
              ))}
              {hotRows.length === 0 && <tr><td colSpan="6" className="muted">Nobody yet. Visits recorded as Interested, Requested a demo or Asked for pricing show up here.</td></tr>}
            </tbody>
          </table>
        </div>
      </section>
      {drill && <DrillModal drill={drill} productId={productId} onClose={() => setDrill(null)} />}
    </>
  )
}
