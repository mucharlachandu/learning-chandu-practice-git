import { NavLink, Outlet, useNavigate } from 'react-router-dom'
import { api } from '../api/client'
import { useAuth } from '../auth/AuthContext'
import { useApi } from './useApi'

function Brand() {
  return (
    <span className="brand">
      <svg aria-hidden="true" viewBox="0 0 32 32" width="28" height="28"><rect width="32" height="32" rx="7" fill="currentColor" /><path d="M9 22V10h7a5 5 0 0 1 0 10h-2l5 4" fill="none" stroke="#f2c14e" strokeWidth="3" strokeLinecap="round" strokeLinejoin="round" /></svg>
      <span>Quillstone <strong>Digital Bank</strong></span>
    </span>
  )
}

export function SimulationBanner() {
  return <div className="sim-banner" role="note">Simulation only. All customers, accounts and money are synthetic.</div>
}

export function AppLayout() {
  const { me, isStaff, isAdmin, isCustomer, logout } = useAuth()
  const navigate = useNavigate()
  const unread = useApi(s => api.get<{ count: number }>('/api/notifications/unread-count', s), [])

  return (
    <>
      <a href="#main" className="skip-link">Skip to main content</a>
      <SimulationBanner />
      <header className="topbar">
        <div className="container topbar-inner">
          <NavLink to="/" className="brand-link" aria-label="Quillstone Digital Bank home"><Brand /></NavLink>
          <nav aria-label="Main" className="mainnav">
            {isCustomer && <>
              <NavLink to="/" end>Overview</NavLink>
              <NavLink to="/move-money">Move money</NavLink>
              <NavLink to="/cards">Cards</NavLink>
              <NavLink to="/loans">Loans</NavLink>
            </>}
            {isStaff && <>
              <NavLink to="/staff" end>Dashboard</NavLink>
              <NavLink to="/staff/customers">Customers</NavLink>
              <NavLink to="/staff/accounts">Accounts</NavLink>
              <NavLink to="/staff/transactions">Transactions</NavLink>
              <NavLink to="/staff/loans">Loans</NavLink>
            </>}
            {isAdmin && <>
              <NavLink to="/admin/reconciliation">Reconciliation</NavLink>
              <NavLink to="/admin/audit">Audit</NavLink>
              <NavLink to="/admin/users">Users</NavLink>
            </>}
          </nav>
          <div className="usernav">
            <NavLink to="/notifications" className="bell" aria-label={`Notifications, ${unread.data?.count ?? 0} unread`}>
              <span aria-hidden="true">🔔</span>{!!unread.data?.count && <span className="count">{unread.data.count}</span>}
            </NavLink>
            {isCustomer && <NavLink to="/profile">Profile</NavLink>}
            <span className="who" title={me?.email}>{me?.displayName}</span>
            <button type="button" className="btn ghost small" onClick={async () => {
              // Leave the protected area first, so the sign-in page is not told to return here for the next user.
              navigate('/login', { replace: true, state: null })
              await logout()
            }}>Sign out</button>
          </div>
        </div>
      </header>
      <main id="main" className="container main" tabIndex={-1}>
        <Outlet />
      </main>
      <footer className="footer container">Quillstone Digital Bank is a fictional bank for demonstration. No real money is involved.</footer>
    </>
  )
}

export function PublicLayout() {
  return (
    <>
      <SimulationBanner />
      <main id="main" className="auth-shell">
        <div className="auth-card">
          <div className="auth-brand"><Brand /></div>
          <Outlet />
        </div>
      </main>
    </>
  )
}
