import { useEffect, useRef, useState } from 'react'
import { NavLink, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import Dashboard from './pages/Dashboard.jsx'
import Leads from './pages/Leads.jsx'
import Accounts from './pages/Accounts.jsx'
import AccountDetail from './pages/AccountDetail.jsx'
import Contacts from './pages/Contacts.jsx'
import Pipeline from './pages/Pipeline.jsx'
import Products from './pages/Products.jsx'
import Import from './pages/Import.jsx'
import RoutePlanner from './pages/RoutePlanner.jsx'
import Reach from './pages/Reach.jsx'
import Customers from './pages/Customers.jsx'
import VisitReport from './pages/VisitReport.jsx'
import Campaign from './pages/Campaign.jsx'
import FollowUpsPage from './pages/FollowUpsPage.jsx'
import { useProduct } from './product.jsx'
import { useAuth } from './AuthGate.jsx'

// Pages filtered by the product switcher.
const productLinks = [
  ['/', 'Dashboard'],
  ['/visits', 'Visit report'],
  ['/leads', 'Leads'],
  ['/followups', "Today's follow-ups"],
  ['/campaign', 'Campaign plan'],
  ['/reach', 'Digital reach'],
  ['/route', 'Route planner'],
  ['/pipeline', 'Pipeline'],
  ['/customers', 'Customers'],
  ['/accounts', 'Accounts'],
  ['/contacts', 'Contacts'],
  ['/import', 'Import leads'],
]

// Pages that apply to the whole business, independent of the selected product.
const globalLinks = [
  ['/products', 'Products'],
]

// Bottom tab bar on phones: the pages a field salesperson uses most.
const tabLinks = [
  ['/', 'Home', '⌂'],
  ['/followups', 'Follow-ups', '☑'],
  ['/route', 'Route', '⌖'],
  ['/leads', 'Leads', '☰'],
]

const Item = ({ to, label }) => (
  <NavLink to={to} end={to === '/'} className={({ isActive }) => (isActive ? 'active' : '')}>{label}</NavLink>
)

// On phones each table row is shown as a card; label every cell with its column heading.
function useTableLabels(ref) {
  useEffect(() => {
    const root = ref.current
    if (!root) return
    const label = () => {
      root.querySelectorAll('.tbl-wrap table').forEach((t) => {
        const heads = [...t.querySelectorAll('thead th')].map((th) => th.dataset.label ?? th.textContent.trim())
        if (!heads.length) return
        t.querySelectorAll('tbody tr').forEach((tr) => {
          let i = 0
          for (const td of tr.children) {
            const h = heads[i] ?? ''
            if (td.getAttribute('data-label') !== h) td.setAttribute('data-label', h)
            i += td.colSpan || 1
          }
        })
      })
    }
    label()
    const obs = new MutationObserver(label)
    obs.observe(root, { childList: true, subtree: true })
    return () => obs.disconnect()
  }, [ref])
}

function ProductSelect({ meta, productId, product, setProductId }) {
  return (
    <select aria-label="Viewing product" value={productId} onChange={(e) => setProductId(e.target.value)} style={{ borderLeft: `4px solid ${product?.color ?? 'transparent'}` }}>
      <option value="">All products</option>
      {meta.products.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
    </select>
  )
}

export default function App() {
  const productCtx = useProduct()
  const { username, signOut } = useAuth()
  const [navOpen, setNavOpen] = useState(false)
  const { pathname } = useLocation()
  const mainRef = useRef(null)
  useTableLabels(mainRef)

  // Start each page at the top.
  useEffect(() => { window.scrollTo(0, 0) }, [pathname])
  useEffect(() => {
    document.body.classList.toggle('nav-open', navOpen)
    const h = (e) => e.key === 'Escape' && setNavOpen(false)
    window.addEventListener('keydown', h)
    return () => window.removeEventListener('keydown', h)
  }, [navOpen])

  return (
    <div className="shell">
      <header className="topbar">
        <button className="icon-btn" aria-label="Open menu" aria-expanded={navOpen} onClick={() => setNavOpen(true)}>☰</button>
        <span className="brand">Sivayaan CRM</span>
        <ProductSelect {...productCtx} />
      </header>

      {navOpen && <div className="scrim" onClick={() => setNavOpen(false)} />}
      <nav className={`side ${navOpen ? 'open' : ''}`} aria-label="Main menu" onClick={(e) => e.target.closest('a') && setNavOpen(false)}>
        <div className="side-head">
          <div>
            <h1>Sivayaan CRM</h1>
            <small>Sales across all products</small>
          </div>
          <button className="icon-btn close" aria-label="Close menu" onClick={() => setNavOpen(false)}>×</button>
        </div>

        <div className="section">
          <div className="section-title">Sales</div>
          <label className="pick">
            Viewing product
            <ProductSelect {...productCtx} />
          </label>
          {productLinks.map(([to, label]) => <Item key={to} to={to} label={label} />)}
        </div>

        <div className="section">
          <div className="section-title">Global</div>
          {globalLinks.map(([to, label]) => <Item key={to} to={to} label={label} />)}
        </div>

        <div className="section signout">
          <small>Signed in as <b>{username}</b></small>
          <button className="sm" onClick={signOut}>Sign out</button>
        </div>
      </nav>

      <main className="main" ref={mainRef}>
        <Routes>
          <Route path="/" element={<Dashboard />} />
          <Route path="/leads" element={<Leads />} />
          <Route path="/accounts" element={<Accounts />} />
          <Route path="/accounts/:id" element={<AccountDetail />} />
          <Route path="/contacts" element={<Contacts />} />
          <Route path="/pipeline" element={<Pipeline />} />
          <Route path="/customers" element={<Customers />} />
          <Route path="/followups" element={<FollowUpsPage />} />
          <Route path="/visits" element={<VisitReport />} />
          <Route path="/campaign" element={<Campaign />} />
          <Route path="/reach" element={<Reach />} />
          <Route path="/route" element={<RoutePlanner />} />
          <Route path="/import" element={<Import />} />
          <Route path="/products" element={<Products />} />
          <Route path="*" element={<Navigate to="/" replace />} />
        </Routes>
      </main>

      <nav className="tabbar" aria-label="Quick links">
        {tabLinks.map(([to, label, ico]) => (
          <NavLink key={to} to={to} end={to === '/'} className={({ isActive }) => (isActive ? 'active' : '')}>
            <span className="ico" aria-hidden="true">{ico}</span>{label}
          </NavLink>
        ))}
        <button onClick={() => setNavOpen(true)} aria-label="More pages"><span className="ico" aria-hidden="true">⋯</span>More</button>
      </nav>
    </div>
  )
}
