import { useState, type FormEvent } from 'react'
import { api, query } from '../../api/client'
import type { AuditLog, Paged, Reconciliation, User } from '../../api/types'
import { useApi } from '../../components/useApi'
import { Badge, Empty, ErrorAlert, Field, Money, Pager, Section, Select, SuccessAlert, formatDate, useAction } from '../../components/ui'

export function ReconciliationPage() {
  const [report, setReport] = useState<Reconciliation | null>(null)
  const { busy, error, run } = useAction()
  return (
    <Section title="Ledger reconciliation" actions={<button className="btn primary" disabled={busy} onClick={() => void run(() => api.post<Reconciliation>('/api/admin/reconciliation')).then(r => r && setReport(r))}>{busy ? 'Running…' : 'Run reconciliation'}</button>}>
      <p className="hint">Checks that every journal is balanced, every cached balance equals its ledger entries, and all balances net to zero per currency.</p>
      <ErrorAlert error={error} />
      {report && <>
        {report.balanced ? <SuccessAlert>Ledger is balanced. {report.accountsChecked} accounts and {report.transactionsChecked} transactions checked at {formatDate(report.runAt)}.</SuccessAlert>
          : <div className="alert error" role="alert">Discrepancies found. Staff have been alerted.</div>}
        <table>
          <thead><tr><th>Currency</th><th className="num">Total debits</th><th className="num">Total credits</th><th className="num">Sum of balances</th></tr></thead>
          <tbody>{report.totals.map(t => <tr key={t.currency}><td>{t.currency}</td><td className="num"><Money amount={t.totalDebits} currency={t.currency} /></td>
            <td className="num"><Money amount={t.totalCredits} currency={t.currency} /></td><td className="num"><Money amount={t.sumOfBalances} currency={t.currency} /></td></tr>)}</tbody>
        </table>
        {report.accountMismatches.length > 0 && <><h3>Account mismatches</h3><ul>{report.accountMismatches.map(m => <li key={m.accountId}>{m.accountNumber}: cached {m.cachedBalance}, ledger {m.ledgerBalance}</li>)}</ul></>}
        {report.unbalancedTransactions.length > 0 && <><h3>Unbalanced transactions</h3><ul>{report.unbalancedTransactions.map(r => <li key={r}>{r}</li>)}</ul></>}
      </>}
    </Section>
  )
}

export function AuditPage() {
  const [filters, setFilters] = useState({ action: '', entityType: '', entityId: '', from: '', to: '', page: 1 })
  const [search, setSearch] = useState(filters)
  const list = useApi(s => api.get<Paged<AuditLog>>(`/api/admin/audit-logs${query({ ...search, pageSize: 50 })}`, s), [search])
  return (
    <Section title="Audit log">
      <form className="filters" onSubmit={e => { e.preventDefault(); setSearch({ ...filters, page: 1 }) }}>
        <Field label="Action starts with" placeholder="e.g. ledger." value={filters.action} onChange={e => setFilters({ ...filters, action: e.target.value })} />
        <Select label="Entity" value={filters.entityType} onChange={e => setFilters({ ...filters, entityType: e.target.value })}>
          <option value="">Any</option>{['User', 'Customer', 'Account', 'LedgerTransaction', 'Card', 'Loan', 'Ledger'].map(t => <option key={t}>{t}</option>)}
        </Select>
        <Field label="Entity id" value={filters.entityId} onChange={e => setFilters({ ...filters, entityId: e.target.value })} />
        <Field label="From" type="date" value={filters.from} onChange={e => setFilters({ ...filters, from: e.target.value })} />
        <Field label="To" type="date" value={filters.to} onChange={e => setFilters({ ...filters, to: e.target.value })} />
        <button className="btn">Search</button>
      </form>
      <ErrorAlert error={list.error} />
      {list.data?.items.length === 0 && <Empty>No audit records match.</Empty>}
      {!!list.data?.items.length && <div className="table-wrap"><table className="dense">
        <thead><tr><th>When</th><th>Action</th><th>Entity</th><th>Actor</th><th>Details</th><th>IP</th></tr></thead>
        <tbody>{list.data.items.map(a => (
          <tr key={a.id}><td>{formatDate(a.occurredAt)}</td><td><code>{a.action}</code></td><td>{a.entityType}<br /><small className="mono">{a.entityId}</small></td>
            <td><small className="mono">{a.actorUserId ?? 'system'}</small></td><td><small className="mono wrap">{a.details}</small></td><td>{a.ipAddress}</td></tr>
        ))}</tbody>
      </table></div>}
      {list.data && <Pager page={list.data.page} totalPages={list.data.totalPages} onPage={p => setSearch({ ...search, page: p })} />}
    </Section>
  )
}

export function UsersPage() {
  const [page, setPage] = useState(1)
  const [role, setRole] = useState('')
  const list = useApi(s => api.get<Paged<User>>(`/api/admin/users${query({ page, role, pageSize: 25 })}`, s), [page, role])
  const [form, setForm] = useState({ email: '', displayName: '', password: '', role: 'Employee' })
  const action = useAction()
  async function create(e: FormEvent) {
    e.preventDefault()
    if (await action.run(() => api.post('/api/admin/users', form))) { setForm({ email: '', displayName: '', password: '', role: 'Employee' }); list.reload() }
  }
  const toggleLock = (u: User) => void action.run(() => api.post(`/api/admin/users/${u.id}/${u.lockedOut ? 'unlock' : 'lock'}`)).then(r => r && list.reload())
  return (
    <div className="grid two">
      <Section title="Users" actions={<Select label="Role" value={role} onChange={e => { setRole(e.target.value); setPage(1) }}><option value="">All</option>{['Customer', 'Employee', 'Admin'].map(r => <option key={r}>{r}</option>)}</Select>}>
        <ErrorAlert error={list.error ?? action.error} />
        {!!list.data?.items.length && <div className="table-wrap"><table>
          <thead><tr><th>User</th><th>Roles</th><th>Last sign-in</th><th><span className="sr-only">Actions</span></th></tr></thead>
          <tbody>{list.data.items.map(u => (
            <tr key={u.id}><td>{u.displayName}<br /><small>{u.email}</small></td><td>{u.roles.join(', ')} {u.lockedOut && <Badge value="Locked" />}</td>
              <td>{u.lastLoginAt ? formatDate(u.lastLoginAt) : '—'}</td>
              <td><button className="btn small" disabled={action.busy} onClick={() => toggleLock(u)}>{u.lockedOut ? 'Unlock' : 'Lock'}</button></td></tr>
          ))}</tbody>
        </table></div>}
        {list.data && <Pager page={list.data.page} totalPages={list.data.totalPages} onPage={setPage} />}
      </Section>
      <Section title="Create staff user">
        <form onSubmit={create} noValidate>
          <Field label="Email" type="email" required value={form.email} onChange={e => setForm({ ...form, email: e.target.value })} />
          <Field label="Display name" required value={form.displayName} onChange={e => setForm({ ...form, displayName: e.target.value })} />
          <Field label="Initial password" type="password" autoComplete="new-password" required value={form.password} onChange={e => setForm({ ...form, password: e.target.value })} />
          <Select label="Role" value={form.role} onChange={e => setForm({ ...form, role: e.target.value })}><option>Employee</option><option>Admin</option></Select>
          <button className="btn primary" disabled={action.busy}>Create</button>
        </form>
      </Section>
    </div>
  )
}
