import { useState, type FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { api, newIdempotencyKey, query } from '../../api/client'
import type { Account, Loan, LoanQuote } from '../../api/types'
import { useAuth } from '../../auth/AuthContext'
import { useApi } from '../../components/useApi'
import { Badge, Empty, ErrorAlert, Field, Loading, Money, Section, Select, formatDay, useAction } from '../../components/ui'

export function LoansPage() {
  const loans = useApi(s => api.get<Loan[]>('/api/loans', s), [])
  const accounts = useApi(s => api.get<Account[]>('/api/accounts', s), [])
  return (
    <>
      <h1>Loans</h1>
      <div className="grid two">
        <Section title="Your loans">
          {loans.loading && <Loading />}
          {loans.data?.length === 0 && <Empty>No loans yet.</Empty>}
          <ul className="account-list">
            {loans.data?.map(l => (
              <li key={l.id}><Link className="account-tile" to={`/loans/${l.id}`}>
                <span><strong>{l.purpose}</strong><small>{l.termMonths} months · applied {formatDay(l.createdAt)}</small></span>
                <span className="tile-right"><Money amount={l.principal} currency={l.currency} /><Badge value={l.status} /></span>
              </Link></li>
            ))}
          </ul>
        </Section>
        <ApplyForm accounts={(accounts.data ?? []).filter(a => (a.kind === 'Checking' || a.kind === 'Savings') && a.status !== 'Closed')} onApplied={loans.reload} />
      </div>
    </>
  )
}

function ApplyForm({ accounts, onApplied }: { accounts: Account[]; onApplied: () => void }) {
  const [form, setForm] = useState({ amount: '5000', termMonths: '12', purpose: '', disbursementAccountId: '' })
  const [quote, setQuote] = useState<LoanQuote | null>(null)
  const { busy, error, run } = useAction()
  const getQuote = () => run(() => api.get<LoanQuote>(`/api/loans/quote${query({ amount: form.amount, termMonths: form.termMonths })}`)).then(q => q && setQuote(q))
  async function submit(e: FormEvent) {
    e.preventDefault()
    const loan = await run(() => api.post<Loan>('/api/loans', {
      amount: Number(form.amount), termMonths: Number(form.termMonths), purpose: form.purpose,
      disbursementAccountId: form.disbursementAccountId || accounts[0]?.id,
    }))
    if (loan) { setForm({ ...form, purpose: '' }); setQuote(null); onApplied() }
  }
  return (
    <Section title="Apply for a loan">
      <form onSubmit={submit} noValidate>
        <ErrorAlert error={error} />
        <div className="row">
          <Field label="Amount (500–100,000)" inputMode="decimal" value={form.amount} onChange={e => setForm({ ...form, amount: e.target.value })} />
          <Field label="Term (3–84 months)" inputMode="numeric" value={form.termMonths} onChange={e => setForm({ ...form, termMonths: e.target.value })} />
        </div>
        <Field label="Purpose" maxLength={200} required value={form.purpose} onChange={e => setForm({ ...form, purpose: e.target.value })} />
        <Select label="Pay out to" value={form.disbursementAccountId} onChange={e => setForm({ ...form, disbursementAccountId: e.target.value })}>
          {accounts.map(a => <option key={a.id} value={a.id}>{a.name} ({a.accountNumber})</option>)}
        </Select>
        <div className="actions">
          <button type="button" className="btn" disabled={busy} onClick={() => void getQuote()}>Get quote</button>
          <button className="btn primary" disabled={busy || accounts.length === 0}>Submit application</button>
        </div>
        {quote && <p role="status" className="quote">Indicative: <Money amount={quote.monthlyPayment} />/month at {quote.annualRatePercent}% p.a., total interest <Money amount={quote.totalInterest} />. Final rate is set on approval.</p>}
      </form>
    </Section>
  )
}

export function LoanDetailPage() {
  const { id } = useParams()
  const { isCustomer } = useAuth()
  const loan = useApi(s => api.get<Loan>(`/api/loans/${id}`, s), [id])
  const accounts = useApi(s => isCustomer ? api.get<Account[]>('/api/accounts', s) : Promise.resolve([] as Account[]), [isCustomer])
  const [from, setFrom] = useState('')
  const action = useAction()
  if (loan.loading) return <Loading />
  if (loan.error) return <ErrorAlert error={loan.error} />
  const l = loan.data!
  const next = l.installments.find(i => i.status === 'Due')
  return (
    <>
      <p><Link to={isCustomer ? '/loans' : '/staff/loans'}>← Loans</Link></p>
      <h1>{l.purpose} <Badge value={l.status} /></h1>
      <dl className="stats">
        <div><dt>Principal</dt><dd><Money amount={l.principal} currency={l.currency} /></dd></div>
        <div><dt>Outstanding</dt><dd><Money amount={l.outstandingPrincipal} currency={l.currency} /></dd></div>
        <div><dt>Rate</dt><dd>{l.annualRatePercent !== null ? `${l.annualRatePercent}% p.a.` : '—'}</dd></div>
        <div><dt>Term</dt><dd>{l.termMonths} months</dd></div>
      </dl>
      {l.rejectionReason && <p className="alert error">Declined: {l.rejectionReason}</p>}
      {isCustomer && next && l.status === 'Active' && (
        <Section title="Make a repayment">
          <ErrorAlert error={action.error} />
          <form className="inline-form" onSubmit={e => { e.preventDefault(); void action.run(() => api.post(`/api/loans/${l.id}/repayments`, { fromAccountId: from || undefined }, newIdempotencyKey())).then(r => r && loan.reload()) }}>
            <Select label="Pay from" value={from} onChange={e => setFrom(e.target.value)}>
              <option value="">Disbursement account ({l.disbursementAccountNumber})</option>
              {(accounts.data ?? []).filter(a => (a.kind === 'Checking' || a.kind === 'Savings') && a.id !== l.disbursementAccountId && a.status !== 'Closed')
                .map(a => <option key={a.id} value={a.id}>{a.name} ({a.accountNumber})</option>)}
            </Select>
            <button className="btn primary" disabled={action.busy}>Pay installment {next.number}: <Money amount={next.total} currency={l.currency} /></button>
          </form>
        </Section>
      )}
      {l.installments.length > 0 && (
        <Section title="Repayment schedule">
          <div className="table-wrap"><table>
            <thead><tr><th>#</th><th>Due</th><th className="num">Principal</th><th className="num">Interest</th><th className="num">Total</th><th>Status</th><th>Reference</th></tr></thead>
            <tbody>{l.installments.map(i => (
              <tr key={i.number}><td>{i.number}</td><td>{formatDay(i.dueDate)}</td><td className="num"><Money amount={i.principal} /></td>
                <td className="num"><Money amount={i.interest} /></td><td className="num"><Money amount={i.total} /></td><td><Badge value={i.status} /></td>
                <td>{i.transactionReference && <Link to={`/transactions/${i.transactionReference}`}>{i.transactionReference}</Link>}</td></tr>
            ))}</tbody>
          </table></div>
        </Section>
      )}
    </>
  )
}
