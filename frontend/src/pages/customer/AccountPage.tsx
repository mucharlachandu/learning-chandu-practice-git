import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { api, query } from '../../api/client'
import type { Account, HistoryItem, Paged, Statement } from '../../api/types'
import { useAuth } from '../../auth/AuthContext'
import { useApi } from '../../components/useApi'
import { Badge, Empty, ErrorAlert, Field, Loading, Money, Pager, Section, Select, formatDate, useAction } from '../../components/ui'

const today = () => new Date().toISOString().slice(0, 10)
const monthAgo = () => new Date(Date.now() - 30 * 864e5).toISOString().slice(0, 10)

export function AccountPage() {
  const { id } = useParams()
  const { isCustomer } = useAuth()
  const account = useApi(s => api.get<Account>(`/api/accounts/${id}`, s), [id])
  const [filters, setFilters] = useState({ page: 1, type: '', from: '', to: '', sort: '' })
  const history = useApi(s => api.get<Paged<HistoryItem>>(`/api/accounts/${id}/transactions${query({ ...filters, pageSize: 15 })}`, s), [id, filters])
  const [range, setRange] = useState({ from: monthAgo(), to: today() })
  const [statement, setStatement] = useState<Statement | null>(null)
  const action = useAction()

  if (account.loading) return <Loading />
  if (account.error) return <ErrorAlert error={account.error} />
  const a = account.data!

  return (
    <>
      <p><Link to="/">← Back</Link></p>
      <div className="account-hero">
        <div>
          <h1>{a.name}</h1>
          <p className="muted">{a.kind} · {a.accountNumber} · {a.currency} <Badge value={a.status} /></p>
        </div>
        <div className="hero-balance">
          <span className="muted">{a.kind === 'CreditCard' ? 'Balance owed' : 'Balance'}</span>
          <Money amount={a.balance} currency={a.currency} />
          {a.overdraftLimit > 0 && <small>Available credit <Money amount={a.availableBalance} currency={a.currency} /></small>}
        </div>
      </div>
      {isCustomer && a.status !== 'Closed' && (
        <p className="actions">
          <Link className="btn primary" to={`/move-money?from=${a.id}`}>Move money</Link>
          {a.balance === 0 && a.kind !== 'CreditCard' && (
            <button className="btn ghost" disabled={action.busy} onClick={() => {
              if (confirm('Close this account? This cannot be undone.'))
                void action.run(() => api.post(`/api/accounts/${a.id}/close`, { reason: 'Closed by customer' })).then(r => r && account.reload())
            }}>Close account</button>
          )}
        </p>
      )}
      <ErrorAlert error={action.error} />

      <Section title="Transactions">
        <form className="filters" onSubmit={e => e.preventDefault()} aria-label="Filter transactions">
          <Select label="Type" value={filters.type} onChange={e => setFilters({ ...filters, page: 1, type: e.target.value })}>
            <option value="">All</option>
            {['Deposit', 'Withdrawal', 'Transfer', 'CardPurchase', 'Reversal', 'LoanDisbursement', 'LoanRepayment'].map(t => <option key={t} value={t}>{t}</option>)}
          </Select>
          <Field label="From" type="date" value={filters.from} onChange={e => setFilters({ ...filters, page: 1, from: e.target.value })} />
          <Field label="To" type="date" value={filters.to} onChange={e => setFilters({ ...filters, page: 1, to: e.target.value })} />
          <Select label="Sort" value={filters.sort} onChange={e => setFilters({ ...filters, page: 1, sort: e.target.value })}>
            <option value="">Newest first</option><option value="date">Oldest first</option>
            <option value="-amount">Largest amount</option><option value="amount">Smallest amount</option>
          </Select>
        </form>
        <ErrorAlert error={history.error} />
        {history.data?.items.length === 0 && <Empty>No transactions match.</Empty>}
        {!!history.data?.items.length && (
          <div className="table-wrap">
            <table>
              <caption className="sr-only">Account transactions</caption>
              <thead><tr><th scope="col">Date</th><th scope="col">Description</th><th scope="col">Reference</th><th scope="col" className="num">Amount</th><th scope="col" className="num">Balance</th></tr></thead>
              <tbody>
                {history.data.items.map(t => (
                  <tr key={t.transactionId + t.direction}>
                    <td>{formatDate(t.createdAt)}</td>
                    <td>{t.description} {t.reversed && <Badge value="Reversed" />}</td>
                    <td><Link to={`/transactions/${t.reference}`}>{t.reference}</Link></td>
                    <td className="num"><Money amount={t.amount} currency={t.currency} signed={t.direction} /></td>
                    <td className="num"><Money amount={t.balanceAfter} currency={t.currency} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {history.data && <Pager page={history.data.page} totalPages={history.data.totalPages} onPage={p => setFilters({ ...filters, page: p })} />}
      </Section>

      <Section title="Statement">
        <form className="filters" onSubmit={e => { e.preventDefault(); void action.run(() => api.get<Statement>(`/api/accounts/${id}/statement${query(range)}`)).then(s => s && setStatement(s)) }}>
          <Field label="From" type="date" required value={range.from} onChange={e => setRange({ ...range, from: e.target.value })} />
          <Field label="To" type="date" required value={range.to} onChange={e => setRange({ ...range, to: e.target.value })} />
          <button className="btn" disabled={action.busy}>Generate</button>
          {statement && <button type="button" className="btn ghost" onClick={() => window.print()}>Print</button>}
        </form>
        {statement && (
          <div className="statement printable">
            <h3>Statement {statement.from} – {statement.to} · {statement.account.accountNumber}</h3>
            <dl className="stats">
              <div><dt>Opening balance</dt><dd><Money amount={statement.openingBalance} /></dd></div>
              <div><dt>Credits</dt><dd><Money amount={statement.totalCredits} /></dd></div>
              <div><dt>Debits</dt><dd><Money amount={-statement.totalDebits} /></dd></div>
              <div><dt>Closing balance</dt><dd><Money amount={statement.closingBalance} /></dd></div>
            </dl>
            {statement.lines.length === 0 ? <Empty>No activity in this period.</Empty> : (
              <table>
                <thead><tr><th>Date</th><th>Description</th><th>Reference</th><th className="num">Amount</th><th className="num">Balance</th></tr></thead>
                <tbody>{statement.lines.map(l => (
                  <tr key={l.reference + l.direction}><td>{formatDate(l.postedAt)}</td><td>{l.description}</td><td>{l.reference}</td>
                    <td className="num"><Money amount={l.amount} signed={l.direction as 'Debit' | 'Credit'} /></td><td className="num"><Money amount={l.balanceAfter} /></td></tr>
                ))}</tbody>
              </table>
            )}
          </div>
        )}
      </Section>
    </>
  )
}
