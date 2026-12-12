import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { HashRouter } from 'react-router-dom'
import './styles.css'
import App from './App.jsx'
import { ProductProvider } from './product.jsx'
import AuthGate from './AuthGate.jsx'

// HashRouter keeps the page in the # part of the address (/#/leads), so the host only ever serves "/".
// Reloading or sharing any page then works on Cloudflare without a single-page-app fallback setting.
createRoot(document.getElementById('root')).render(
  <StrictMode>
    <HashRouter>
      <AuthGate>
        <ProductProvider>
          <App />
        </ProductProvider>
      </AuthGate>
    </HashRouter>
  </StrictMode>,
)
