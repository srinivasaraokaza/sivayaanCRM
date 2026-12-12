import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api, dateStr, money } from '../api'
import { Badge, ErrorBox, Modal, Pager, ProductTag, SortTh, Tile, sortRows, useLoad, useSort } from '../ui.jsx'
import { useProduct } from '../product.jsx'
import { moneyShort } from '../util.js'
import { BarList, ColumnChart } from '../components/Charts.jsx'
import Board from '../components/Board.jsx'
import CustomerList from '../components/CustomerList.jsx'
import FollowUps from '../components/FollowUps.jsx'
import { NewLeadModal } from './Leads.jsx'
import MapLinks from '../components/MapLinks.jsx'
import { DrillModal, Num } from '../components/VisitDrill.jsx'

const matOrder = ['Absent', 'Basic', 'Developing', 'Established', 'Advanced']

function Section({ id, title, action, children }) {
  return (
    <section id={id} className="panel" style={{ marginBottom: 14 }}>
      <div className="head" style={{ marginBottom: 10 }}><h3 style={{ margin: 0 }}>{title}</h3>{action}</div>
      {children}
    </section>
  )
}

function LeadsTable({ productId, refreshKey }) {
  const [sort, onSort] = useSort()
  const { data, error } = useLoad(() => api.leads({ productId, pageSize: 8, sort: sort.key, dir: sort.dir }), [productId, refreshKey, sort.key, sort.dir])
  if (error) return <ErrorBox error={error} />
  if (!data) return <p className="muted">Loading…</p>
  const th = (k, label) => <SortTh k={k} sort={sort} onSort={onSort}>{label}</SortTh>
  return (
    <div className="tbl-wrap">
      <table>
        <thead><tr>{th('account', 'Business')}{th('product', 'Product')}{th('source', 'Platform')}{th('priority', 'Priority')}{th('status', 'Status')}{th('followUpDate', 'Follow-up')}</tr></thead>
        <tbody>
          {data.items.map((l) => (
            <tr key={l.id}>
              <td><Link to={`/accounts/${l.accountId}`}>{l.account}</Link><div className="muted">{[l.category, l.landmark].filter(Boolean).join(' · ')}</div>
                <MapLinks latitude={l.latitude} longitude={l.longitude} name={l.account} area={l.landmark} /></td>
              <td><ProductTag name={l.product} color={l.productColor} /></td>
              <td>{l.source ?? <span className="muted">—</span>}</td>
              <td><Badge v={l.priority} /></td>
              <td><Badge v={l.status} /></td>
              <td>{dateStr(l.followUpDate)}</td>
            </tr>
          ))}
          {data.items.length === 0 && <tr><td colSpan="6" className="muted">No leads yet. Use “+ Add Lead” or import a spreadsheet.</td></tr>}
        </tbody>
      </table>
      <p className="muted" style={{ marginBottom: 0 }}>Showing {data.items.length} of {data.total} open leads · <Link to="/leads">View all →</Link></p>
    </div>
  )
}

function VisitSnapshot({ productId }) {
  const [drill, setDrill] = useState(null)
  const { data, error } = useLoad(() => api.visitReport({ productId, period: 'day' }), [productId])
  if (error) return <ErrorBox error={error} />
  if (!data) return <p className="muted">Loading…</p>
  const s = data.summary
  const cols = [['Today', s.today], ['This week', s.week], ['This month', s.month], ['All time', s.total]]
  return (
    <div className="tbl-wrap">
      <table>
        <thead><tr><th />{cols.map(([l]) => <th key={l} className="num">{l}</th>)}</tr></thead>
        <tbody>
          {[['Facilities visited', 'facilities', 'facilities'], ['Qualified leads', 'qualified', 'qualified'], ['In progress', 'inprogress', 'inProgress'], ['Unqualified leads', 'unqualified', 'unqualified'], ['Interested', 'INTERESTED', 'interested'], ['Requested a demo', 'DEMO', 'demo']].map(([label, metric, k]) => (
            <tr key={k}><td>{label}</td>{cols.map(([l, c]) => <td key={l} className="num"><Num v={c[k]} onOpen={() => setDrill({ label, metric, from: c.from, to: c.to, period: l })} /></td>)}</tr>
          ))}
        </tbody>
      </table>
      {drill && <DrillModal drill={drill} productId={productId} onClose={() => setDrill(null)} />}
    </div>
  )
}

// First day of this month as YYYY-MM-DD, matching the server's "this month" (orders are date-only values).
const monthStart = () => { const t = new Date(); return `${t.getFullYear()}-${String(t.getMonth() + 1).padStart(2, '0')}-01` }

/** This month's orders behind the Revenue and Orders tiles, sortable by any column. */
function MonthOrdersModal({ productId, onClose }) {
  const [page, setPage] = useState(1)
  const [sort, toggleSort] = useSort({ key: 'orderDate', dir: 'desc' })
  const onSort = (k) => { toggleSort(k); setPage(1) }
  const { data, error } = useLoad(
    () => api.orders({ productId, from: monthStart(), page, pageSize: 25, sort: sort.key, dir: sort.dir }),
    [productId, page, sort.key, sort.dir],
  )
  const th = (k, label, className) => <SortTh k={k} sort={sort} onSort={onSort} className={className}>{label}</SortTh>
  return (
    <Modal title="Orders this month" onClose={onClose} wide>
      <ErrorBox error={error} />
      {!data && !error && <p className="muted">Loading…</p>}
      {data && (
        <>
          <p className="muted" style={{ marginTop: 0 }}>{data.total} order{data.total === 1 ? '' : 's'} · {money(data.amount)}</p>
          <div className="tbl-wrap">
            <table>
              <thead><tr>{th('orderDate', 'Date')}{th('account', 'Customer')}{th('product', 'Product')}{th('item', 'Item')}{th('quantity', 'Qty', 'num')}{th('amount', 'Amount', 'num')}</tr></thead>
              <tbody>
                {data.items.map((o) => (
                  <tr key={o.id}>
                    <td>{dateStr(o.orderDate)}</td>
                    <td><Link to={`/accounts/${o.accountId}`} onClick={onClose}>{o.account}</Link></td>
                    <td>{o.product ? <ProductTag name={o.product} /> : <span className="muted">—</span>}</td>
                    <td>{o.item ?? <span className="muted">—</span>}</td>
                    <td className="num">{o.quantity}</td>
                    <td className="num">{money(o.amount)}</td>
                  </tr>
                ))}
                {data.items.length === 0 && <tr><td colSpan="6" className="muted">No orders this month yet.</td></tr>}
              </tbody>
            </table>
          </div>
          <Pager page={page} pageSize={25} total={data.total} onPage={setPage} />
        </>
      )}
      <div className="actions"><button type="button" onClick={onClose}>Close</button></div>
    </Modal>
  )
}

export default function Dashboard() {
  const { productId, product } = useProduct()
  const [tick, setTick] = useState(0)
  const [adding, setAdding] = useState(false)
  const [orders, setOrders] = useState(false)
  const [byProductSort, onByProductSort] = useSort()
  const refresh = () => setTick((t) => t + 1)
  const { data: d, error, loading } = useLoad(() => api.dashboard(productId), [productId, tick])

  if (loading && !d) return <p className="muted">Loading…</p>
  if (error) return <ErrorBox error={error} />

  return (
    <>
      <div className="head"><h2>Dashboard{product ? ` — ${product.name}` : ' — all products'}</h2></div>

      {/* 1. Key numbers */}
      <div className="cards">
        {/* Each tile opens the records behind its number. */}
        <Tile onClick={() => setOrders(true)} title="See this month's orders"><div className="n">{moneyShort(d.revenueThisMonth)}</div><div className="l">Revenue · this month</div><div className="muted">{money(d.totalRevenue)} all time</div></Tile>
        <Tile onClick={() => setOrders(true)} title="See this month's orders"><div className="n">{d.ordersThisMonth}</div><div className="l">Orders · this month</div></Tile>
        <Tile to="/customers" title="See customers"><div className="n">{d.customers}</div><div className="l">Customers</div></Tile>
        <Tile to="/leads?created=30&converted=all" title="See leads added in the last 30 days"><div className="n">{d.newLeads30d}</div><div className="l">New leads · 30 days</div></Tile>
        <Tile to="/leads?converted=only" title="See leads converted to deals"><div className="n">{d.conversionRate}%</div><div className="l">Lead conversion rate</div></Tile>
        <Tile to="/followups" title="See follow-ups">
          <div className="n">{d.followUpsToday}</div><div className="l">Follow-ups due today</div>
          {d.followUpsOverdue > 0 && <div style={{ color: 'var(--bad)', fontSize: 12 }}>+ {d.followUpsOverdue} overdue</div>}
        </Tile>
      </div>

      <Section title="Field visits" action={<Link to="/visits">Full visit report →</Link>}>
        <VisitSnapshot productId={productId} />
      </Section>

      {!productId && (
        <Section title="By product">
          <div className="tbl-wrap">
            <table>
              <thead><tr>{[['name', 'Product', ''], ['openLeads', 'Open leads', 'num'], ['openDeals', 'Open deals', 'num'], ['pipeline', 'Pipeline', 'num'], ['wonValue', 'Won', 'num']].map(([k, l, c]) => <SortTh key={k} k={k} sort={byProductSort} onSort={onByProductSort} className={c}>{l}</SortTh>)}</tr></thead>
              <tbody>
                {sortRows(d.byProduct, byProductSort, { name: (p) => p.name, openLeads: (p) => p.openLeads, openDeals: (p) => p.openDeals, pipeline: (p) => p.pipeline, wonValue: (p) => p.wonValue }).map((p) => (
                  <tr key={p.id}>
                    <td><ProductTag name={p.name} color={p.color} /> <span className="muted">{p.industry}</span></td>
                    <td className="num">{p.openLeads}</td><td className="num">{p.openDeals}</td>
                    <td className="num">{money(p.pipeline)}</td><td className="num">{money(p.wonValue)} ({p.wonCount})</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </Section>
      )}

      {/* 2. Leads table */}
      <Section title="Leads" action={<button className="primary" onClick={() => setAdding(true)}>+ Add Lead</button>}>
        <LeadsTable productId={productId} refreshKey={tick} />
      </Section>

      {/* 3. Charts */}
      <div className="grid2">
        <div className="panel">
          <h3>Leads and conversion rate by platform</h3>
          <BarList empty="No leads yet."
            rows={d.bySource.map((s) => ({ label: s.key, value: s.leads, sub: `${s.leads} leads · ${s.rate}%` }))} />
        </div>
        <div className="panel">
          <h3>Top-selling products</h3>
          <BarList empty="No orders yet. Record orders on a customer account."
            rows={d.topSelling.map((s) => ({ label: s.name, value: s.revenue, sub: `${moneyShort(s.revenue)} · ${s.quantity} sold` }))} />
        </div>
      </div>
      <Section title="Monthly revenue (last 12 months)">
        <ColumnChart data={d.monthlyRevenue} labelKey="month" valueKey="revenue" fmt={moneyShort} empty="No orders yet. Record orders on a customer account." />
      </Section>

      {/* 4. Pipeline board */}
      <Section title="Pipeline — bulk deals" action={<Link to="/pipeline">Full board →</Link>}>
        <Board refreshKey={tick} onChanged={refresh} />
      </Section>

      {/* 5. Customers */}
      <Section title="Customers" action={<Link to="/customers">View all →</Link>}>
        <CustomerList pageSize={8} refreshKey={tick} />
      </Section>

      {/* 6. Today's follow-ups */}
      <Section id="followups" title="Today's follow-ups" action={<Link to="/followups">Open page →</Link>}>
        <FollowUps refreshKey={tick} onChanged={refresh} limit={20} />
      </Section>

      {d.hasIntelligence && (
        <Section title="Market intelligence (healthcare study)">
          <p className="muted">{d.highOpportunity} high/priority opportunities · {d.noWebsite} businesses with no website</p>
          <BarList rows={matOrder.map((k) => ({ label: k, value: d.maturity.find((x) => x.key === k)?.count ?? 0 }))} />
        </Section>
      )}

      {orders && <MonthOrdersModal productId={productId} onClose={() => setOrders(false)} />}
      {adding && <NewLeadModal onClose={() => setAdding(false)} onSaved={() => { setAdding(false); refresh() }} />}
    </>
  )
}
