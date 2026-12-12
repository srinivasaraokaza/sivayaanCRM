import { useEffect, useState } from 'react'

export const Badge = ({ v }) => (v ? <span className={`badge ${String(v).replace(/\s/g, '')}`}>{v}</span> : <span className="muted">—</span>)

export const ProductTag = ({ name, color }) => (
  <span className="badge" style={{ background: `${color}22`, color, fontWeight: 600 }}>{name}</span>
)

export function Modal({ title, onClose, wide, children }) {
  useEffect(() => {
    const h = (e) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', h)
    return () => window.removeEventListener('keydown', h)
  }, [onClose])
  return (
    <div className="modal-bg" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className={wide ? 'modal wide' : 'modal'} role="dialog" aria-label={title}>
        <h3>{title}</h3>
        {children}
      </div>
    </div>
  )
}

export function Pager({ page, pageSize, total, onPage }) {
  const pages = Math.max(1, Math.ceil(total / pageSize))
  // Every page number up to 30 pages; beyond that the first, last and the pages around the current one.
  const nums = []
  for (let n = 1; n <= pages; n++) {
    if (pages <= 30 || n === 1 || n === pages || Math.abs(n - page) <= 2) nums.push(n)
    else if (nums[nums.length - 1] !== '…') nums.push('…')
  }
  return (
    <div className="pager">
      <button disabled={page <= 1} onClick={() => onPage(page - 1)}>Prev</button>
      <div className="pages">
        {nums.map((n, i) => n === '…'
          ? <span key={`gap${i}`} className="muted">{n}</span>
          : <button key={n} className={n === page ? 'primary' : ''} aria-current={n === page ? 'page' : undefined} onClick={() => n !== page && onPage(n)}>{n}</button>)}
      </div>
      <button disabled={page >= pages} onClick={() => onPage(page + 1)}>Next</button>
      <span className="muted">Page {page} of {pages} · {total} records</span>
    </div>
  )
}

export function useDebounced(value, ms = 300) {
  const [v, setV] = useState(value)
  useEffect(() => {
    const t = setTimeout(() => setV(value), ms)
    return () => clearTimeout(t)
  }, [value, ms])
  return v
}

// Loads async data; returns {data, error, loading, reload}
export function useLoad(fn, deps) {
  const [state, setState] = useState({ data: null, error: null, loading: true })
  const [tick, setTick] = useState(0)
  useEffect(() => {
    let live = true
    setState((s) => ({ ...s, loading: true }))
    fn().then(
      (data) => live && setState({ data, error: null, loading: false }),
      (e) => live && setState({ data: null, error: e.message, loading: false }),
    )
    return () => { live = false }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...deps, tick])
  return { ...state, reload: () => setTick((t) => t + 1) }
}

export const ErrorBox = ({ error }) => (error ? <div className="err">{error}</div> : null)
