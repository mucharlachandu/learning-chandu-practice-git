import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { api, query } from '../../api/client'
import type { Account, Card, Customer, Dashboard, Loan, MonitoringItem, Notification, Paged } from '../../api/types'
import { useApi } from '../../components/useApi'
import { Badge, Empty, ErrorAlert, Field, Loading, Money, Pager, Section, Select, formatDate, formatDay, useAction } from '../../components/ui'

export function StaffDashboard() {
  const dash = useApi(s => api.get<Dashboard>('/api/staff/dashboard', s), [])
  const alerts = useApi(s => api.get<Paged<Notification>>('/api/staff/alerts?unreadOnly=true&pageSize=10', s), [])
  if (dash.loading) return <Loading />
  if (dash.error) return <ErrorAlert error={dash.error} />
  const d = dash.data!
  return (
    <>
      <h1>Operations dashboard</h1>
      <dl className="kpis">
        <div><dt>Customers</dt><dd>{d.totalCustomers}</dd></div>
        <div><dt>Open accounts</dt><dd>{d.openAccounts}</dd></div>
        <div><dt>Transactions (24h)</dt><dd>{d.transactionsLast24h}</dd></div>
        <div><dt>Volume (24h)</dt><dd><Money amount={d.volumeLast24h} /></dd></div>
        <div><dt>Large txns (24h)</dt><dd>{d.largeTransactionsLast24h}</dd></div>
        <div><dt>Pending loans</dt><dd><Link to="/staff/loans">{d.pendingLoans}</Link></dd></div>
        <div><dt>Loan book</dt><dd><Money amount={d.outstandingLoanPrincipal} /></dd></div>
        <div><dt>Unread alerts</dt><dd>{d.unreadAlerts}</dd></div>
      </dl>
      <div className="grid two">
        <Section title="Balances by product">
          <table>
            <thead><tr><th>Product</th><th>Currency</th><th className="num">Accounts</th><th className="num">Total balance</th></tr></thead>
            <tbody>{d.balances.map(b => <tr key={b.kind + b.currency}><td>{b.kind}</td><td>{b.currency}</td><td className="num">{b.accounts}</td><td className="num"><Money amount={b.totalBalance} currency={b.currency} /></td></tr>)}</tbody>
          </table>
          <h3>Customers by status</h3>
          <ul className="inline-list">{d.customersByStatus.map(c => <li key={c.key}><Badge value={c.key} /> {c.count}</li>)}</ul>
        </Section>
        <Section title="Alerts">
          {alerts.data?.items.length === 0 && <Empty>No unread alerts.</Empty>}
          <ul className="feed">{alerts.data?.items.map(a => (
            <li key={a.id} className="unread"><strong>{a.title}</strong><span>{a.body}</span><time>{formatDate(a.createdAt)}</time>
              <button className="btn link" onClick={() => void api.post(`/api/staff/alerts/${a.id}/read`).then(alerts.reload)}>Dismiss</button></li>
          ))}</ul>
        </Section>
      </div>
    </>
  )
}

export function StaffCustomersPage() {
  const [filters, setFilters] = useState({ query: '', status: '', page: 1 })
  const [search, setSearch] = useState(filters)
  const list = useApi(s => api.get<Paged<Customer>>(`/api/staff/customers${query({ ...search, pageSize: 20 })}`, s), [search])
  return (
    <Section title="Customers">
      <form className="filters" onSubmit={e => { e.preventDefault(); setSearch({ ...filters, page: 1 }) }}>
        <Field label="Name or email" type="search" value={filters.query} onChange={e => setFilters({ ...filters, query: e.target.value })} />
        <Select label="Status" value={filters.status} onChange={e => setFilters({ ...filters, status: e.target.value })}>
          <option value="">Any</option>{['PendingVerification', 'Active', 'Suspended', 'Closed'].map(s => <option key={s}>{s}</option>)}
        </Select>
        <button className="btn">Search</button>
      </form>
      <ErrorAlert error={list.error} />
      {list.data?.items.length === 0 && <Empty>No customers match.</Empty>}
      {!!list.data?.items.length && <div className="table-wrap"><table>
        <thead><tr><th>Name</th><th>Email</th><th>Status</th><th>KYC</th><th>Joined</th></tr></thead>
        <tbody>{list.data.items.map(c => (
          <tr key={c.id}><td><Link to={`/staff/customers/${c.id}`}>{c.firstName} {c.lastName}</Link></td><td>{c.email}</td>
            <td><Badge value={c.status} /></td><td><Badge value={c.kycStatus} /></td><td>{formatDay(c.createdAt)}</td></tr>
        ))}</tbody>
      </table></div>}
      {list.data && <Pager page={list.data.page} totalPages={list.data.totalPages} onPage={p => setSearch({ ...search, page: p })} />}
    </Section>
  )
}

export function StaffCustomerPage() {
  const { id } = useParams()
  const customer = useApi(s => api.get<Customer>(`/api/staff/customers/${id}`, s), [id])
  const accounts = useApi(s => api.get<Paged<Account>>(`/api/staff/accounts${query({ customerId: id, pageSize: 50 })}`, s), [id])
  const cards = useApi(s => api.get<Card[]>(`/api/staff/customers/${id}/cards`, s), [id])
  const [status, setStatus] = useState('Suspended')
  const [reason, setReason] = useState('')
  const action = useAction()
  if (customer.loading) return <Loading />
  if (customer.error) return <ErrorAlert error={customer.error} />
  const c = customer.data!
  return (
    <>
      <p><Link to="/staff/customers">← Customers</Link></p>
      <h1>{c.firstName} {c.lastName} <Badge value={c.status} /></h1>
      <dl className="stats">
        <div><dt>Email</dt><dd>{c.email}</dd></div><div><dt>Phone</dt><dd>{c.phone ?? '—'}</dd></div>
        <div><dt>KYC</dt><dd><Badge value={c.kycStatus} /></dd></div>
        <div><dt>Address</dt><dd>{c.address ? `${c.address.line1}, ${c.address.city} ${c.address.state} ${c.address.postalCode}, ${c.address.country}` : '—'}</dd></div>
      </dl>
      <Section title="Change status">
        <ErrorAlert error={action.error} />
        <form className="inline-form" onSubmit={e => { e.preventDefault(); void action.run(() => api.post(`/api/staff/customers/${id}/status`, { status, reason })).then(r => r && customer.reload()) }}>
          <Select label="New status" value={status} onChange={e => setStatus(e.target.value)}>{['Active', 'Suspended', 'Closed'].map(s => <option key={s}>{s}</option>)}</Select>
          <Field label="Reason" required minLength={3} value={reason} onChange={e => setReason(e.target.value)} />
          <button className="btn primary" disabled={action.busy}>Apply</button>
        </form>
      </Section>
      <AccountsTable title="Accounts" data={accounts.data} onChanged={accounts.reload} />
      <Section title="Cards">
        {cards.data?.length === 0 && <Empty>No cards.</Empty>}
        <ul className="inline-list">{cards.data?.map(cd => <li key={cd.id}>{cd.type} •••• {cd.last4} <Badge value={cd.status} /></li>)}</ul>
      </Section>
    </>
  )
}

function AccountsTable({ title, data, onChanged }: { title: string; data?: Paged<Account>; onChanged: () => void }) {
  const action = useAction()
  const change = (a: Account, op: 'freeze' | 'unfreeze') => {
    const reason = prompt(`Reason to ${op} account ${a.accountNumber}:`)
    if (reason && reason.trim().length >= 3) void action.run(() => api.post(`/api/staff/accounts/${a.id}/${op}`, { reason })).then(r => r && onChanged())
  }
  return (
    <Section title={title}>
      <ErrorAlert error={action.error} />
      {data?.items.length === 0 && <Empty>No accounts.</Empty>}
      {!!data?.items.length && <div className="table-wrap"><table>
        <thead><tr><th>Number</th><th>Type</th><th>Status</th><th className="num">Balance</th><th>Opened</th><th><span className="sr-only">Actions</span></th></tr></thead>
        <tbody>{data.items.map(a => (
          <tr key={a.id}><td><Link to={`/accounts/${a.id}`}>{a.accountNumber}</Link></td><td>{a.kind}</td><td><Badge value={a.status} /></td>
            <td className="num"><Money amount={a.balance} currency={a.currency} /></td><td>{formatDay(a.openedAt)}</td>
            <td>{a.status === 'Active' && <button className="btn small" onClick={() => change(a, 'freeze')}>Freeze</button>}
              {a.status === 'Frozen' && <button className="btn small primary" onClick={() => change(a, 'unfreeze')}>Unfreeze</button>}</td></tr>
        ))}</tbody>
      </table></div>}
    </Section>
  )
}

export function StaffAccountsPage() {
  const [filters, setFilters] = useState({ accountNumber: '', status: '', kind: '', page: 1 })
  const [search, setSearch] = useState(filters)
  const list = useApi(s => api.get<Paged<Account>>(`/api/staff/accounts${query({ ...search, pageSize: 20 })}`, s), [search])
  return (
    <>
      <form className="filters panel" onSubmit={e => { e.preventDefault(); setSearch({ ...filters, page: 1 }) }}>
        <Field label="Account number starts with" inputMode="numeric" value={filters.accountNumber} onChange={e => setFilters({ ...filters, accountNumber: e.target.value })} />
        <Select label="Status" value={filters.status} onChange={e => setFilters({ ...filters, status: e.target.value })}><option value="">Any</option>{['Active', 'Frozen', 'Closed'].map(s => <option key={s}>{s}</option>)}</Select>
        <Select label="Type" value={filters.kind} onChange={e => setFilters({ ...filters, kind: e.target.value })}><option value="">Any</option>{['Checking', 'Savings', 'CreditCard', 'Internal'].map(s => <option key={s}>{s}</option>)}</Select>
        <button className="btn">Search</button>
      </form>
      <ErrorAlert error={list.error} />
      <AccountsTable title="Accounts" data={list.data} onChanged={list.reload} />
      {list.data && <Pager page={list.data.page} totalPages={list.data.totalPages} onPage={p => setSearch({ ...search, page: p })} />}
    </>
  )
}

export function StaffTransactionsPage() {
  const [filters, setFilters] = useState({ reference: '', type: '', minAmount: '', largeOnly: false, page: 1 })
  const [search, setSearch] = useState(filters)
  const list = useApi(s => api.get<Paged<MonitoringItem>>(`/api/staff/transactions${query({ ...search, largeOnly: search.largeOnly || undefined, pageSize: 25 })}`, s), [search])
  const action = useAction()
  const reverse = (t: MonitoringItem) => {
    const reason = prompt(`Reverse ${t.reference} for ${t.amount} ${t.currency}? Enter a reason:`)
    if (reason && reason.trim().length >= 3) void action.run(() => api.post(`/api/staff/transactions/${t.id}/reversal`, { reason })).then(r => r && list.reload())
  }
  return (
    <Section title="Transaction monitoring">
      <form className="filters" onSubmit={e => { e.preventDefault(); setSearch({ ...filters, page: 1 }) }}>
        <Field label="Reference" value={filters.reference} onChange={e => setFilters({ ...filters, reference: e.target.value })} />
        <Select label="Type" value={filters.type} onChange={e => setFilters({ ...filters, type: e.target.value })}>
          <option value="">Any</option>{['Deposit', 'Withdrawal', 'Transfer', 'CardPurchase', 'Reversal', 'LoanDisbursement', 'LoanRepayment'].map(t => <option key={t}>{t}</option>)}
        </Select>
        <Field label="Minimum amount" inputMode="decimal" value={filters.minAmount} onChange={e => setFilters({ ...filters, minAmount: e.target.value })} />
        <label className="check"><input type="checkbox" checked={filters.largeOnly} onChange={e => setFilters({ ...filters, largeOnly: e.target.checked })} /> Large only (≥ 10,000)</label>
        <button className="btn">Filter</button>
      </form>
      <ErrorAlert error={list.error ?? action.error} />
      {list.data?.items.length === 0 && <Empty>No transactions match.</Empty>}
      {!!list.data?.items.length && <div className="table-wrap"><table>
        <thead><tr><th>Date</th><th>Reference</th><th>Type</th><th>Description</th><th className="num">Amount</th><th>Flags</th><th><span className="sr-only">Actions</span></th></tr></thead>
        <tbody>{list.data.items.map(t => (
          <tr key={t.id} className={t.large ? 'flag' : ''}><td>{formatDate(t.createdAt)}</td><td><Link to={`/transactions/${t.reference}`}>{t.reference}</Link></td>
            <td>{t.type}</td><td>{t.description}</td><td className="num"><Money amount={t.amount} currency={t.currency} /></td>
            <td>{t.large && <Badge value="Large" />} {t.reversed && <Badge value="Reversed" />}</td>
            <td>{!t.reversed && !t.isReversal && !t.type.startsWith('Loan') && <button className="btn small danger" disabled={action.busy} onClick={() => reverse(t)}>Reverse</button>}</td></tr>
        ))}</tbody>
      </table></div>}
      {list.data && <Pager page={list.data.page} totalPages={list.data.totalPages} onPage={p => setSearch({ ...search, page: p })} />}
    </Section>
  )
}

export function StaffLoansPage() {
  const [status, setStatus] = useState('Pending')
  const [page, setPage] = useState(1)
  const list = useApi(s => api.get<Paged<Loan>>(`/api/staff/loans${query({ status, page, pageSize: 20 })}`, s), [status, page])
  const action = useAction()
  const approve = (l: Loan) => {
    const rate = prompt(`Annual interest rate (%) for ${l.customerName}'s loan of ${l.principal}:`, '8.5')
    if (rate !== null) void action.run(() => api.post(`/api/staff/loans/${l.id}/approve`, { annualRatePercent: Number(rate) })).then(r => r && list.reload())
  }
  const reject = (l: Loan) => {
    const reason = prompt('Reason for rejection:')
    if (reason && reason.trim().length >= 3) void action.run(() => api.post(`/api/staff/loans/${l.id}/reject`, { reason })).then(r => r && list.reload())
  }
  return (
    <Section title="Loans" actions={<Select label="Status" value={status} onChange={e => { setStatus(e.target.value); setPage(1) }}>
      {['Pending', 'Active', 'Rejected', 'PaidOff'].map(s => <option key={s}>{s}</option>)}</Select>}>
      <ErrorAlert error={list.error ?? action.error} />
      {list.data?.items.length === 0 && <Empty>No {status.toLowerCase()} loans.</Empty>}
      {!!list.data?.items.length && <div className="table-wrap"><table>
        <thead><tr><th>Applied</th><th>Customer</th><th>Purpose</th><th className="num">Amount</th><th>Term</th><th>Status</th><th><span className="sr-only">Actions</span></th></tr></thead>
        <tbody>{list.data.items.map(l => (
          <tr key={l.id}><td>{formatDay(l.createdAt)}</td><td><Link to={`/staff/customers/${l.customerId}`}>{l.customerName}</Link></td>
            <td><Link to={`/loans/${l.id}`}>{l.purpose}</Link></td><td className="num"><Money amount={l.principal} currency={l.currency} /></td>
            <td>{l.termMonths} mo</td><td><Badge value={l.status} /></td>
            <td>{l.status === 'Pending' && <><button className="btn small primary" disabled={action.busy} onClick={() => approve(l)}>Approve</button>{' '}
              <button className="btn small danger" disabled={action.busy} onClick={() => reject(l)}>Reject</button></>}</td></tr>
        ))}</tbody>
      </table></div>}
      {list.data && <Pager page={list.data.page} totalPages={list.data.totalPages} onPage={setPage} />}
    </Section>
  )
}
