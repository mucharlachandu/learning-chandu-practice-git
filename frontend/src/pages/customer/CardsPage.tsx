import { useState, type FormEvent } from 'react'
import { api, newIdempotencyKey } from '../../api/client'
import type { Account, Card, CardAuthorization, Paged } from '../../api/types'
import { useApi } from '../../components/useApi'
import { Badge, Empty, ErrorAlert, Field, Loading, Money, Section, Select, SuccessAlert, formatDate, useAction } from '../../components/ui'

const declineText: Record<string, string> = {
  insufficient_funds: 'Insufficient funds', daily_limit_exceeded: 'Daily limit exceeded', card_not_active: 'Card is frozen or cancelled',
  card_expired: 'Card expired', account_not_active: 'Account is frozen', account_closed: 'Account is closed',
}

export function CardsPage() {
  const cards = useApi(s => api.get<Card[]>('/api/cards', s), [])
  const accounts = useApi(s => api.get<Account[]>('/api/accounts', s), [])
  const [issued, setIssued] = useState<{ number: string; last4: string } | null>(null)
  if (cards.loading) return <Loading />
  return (
    <>
      <h1>Cards</h1>
      {issued && (
        <SuccessAlert>
          Card issued. Your simulated card number is <strong className="mono">{issued.number.replace(/(\d{4})(?=\d)/g, '$1 ')}</strong>.
          It is shown only once; afterwards you will see •••• {issued.last4}.
        </SuccessAlert>
      )}
      <div className="grid two">
        <div>
          {cards.data?.length === 0 && <Empty>You have no cards yet.</Empty>}
          {cards.data?.map(c => <CardPanel key={c.id} card={c} onChange={cards.reload} />)}
        </div>
        <IssueCardForm accounts={accounts.data ?? []} onIssued={(n, l) => { setIssued({ number: n, last4: l }); cards.reload() }} />
      </div>
    </>
  )
}

function CardPanel({ card, onChange }: { card: Card; onChange: () => void }) {
  const action = useAction()
  const [limit, setLimit] = useState(String(card.dailyLimit))
  const [showHistory, setShowHistory] = useState(false)
  const post = (path: string) => action.run(() => api.post(`/api/cards/${card.id}/${path}`)).then(r => r && onChange())
  return (
    <Section title={`${card.type} card •••• ${card.last4}`} actions={<Badge value={card.status} />}>
      <div className={`card-visual ${card.type.toLowerCase()} ${card.status.toLowerCase()}`} aria-hidden="true">
        <span>Quillstone</span><span className="mono">{card.maskedNumber}</span>
        <span>{card.cardholderName}</span><span>{String(card.expiryMonth).padStart(2, '0')}/{String(card.expiryYear).slice(-2)}</span>
      </div>
      <dl className="stats">
        <div><dt>Spent today</dt><dd><Money amount={card.spentToday} /> of <Money amount={card.dailyLimit} /></dd></div>
        {card.creditLimit !== null && <div><dt>Available credit</dt><dd><Money amount={card.availableCredit ?? 0} /> of <Money amount={card.creditLimit} /></dd></div>}
        <div><dt>Linked account</dt><dd>{card.accountNumber}</dd></div>
      </dl>
      <ErrorAlert error={action.error} />
      {card.status !== 'Cancelled' && (
        <div className="actions">
          {card.status === 'Active' && <button className="btn" disabled={action.busy} onClick={() => post('freeze')}>Freeze card</button>}
          {card.status === 'Frozen' && <button className="btn primary" disabled={action.busy} onClick={() => post('unfreeze')}>Unfreeze card</button>}
          <button className="btn ghost danger" disabled={action.busy} onClick={() => { if (confirm('Cancel this card permanently?')) void post('cancel') }}>Cancel card</button>
        </div>
      )}
      {card.status !== 'Cancelled' && (
        <form className="inline-form" onSubmit={e => { e.preventDefault(); void action.run(() => api.put(`/api/cards/${card.id}/limit`, { dailyLimit: Number(limit) })).then(r => r && onChange()) }}>
          <Field label="Daily spending limit (USD)" inputMode="decimal" value={limit} onChange={e => setLimit(e.target.value)} />
          <button className="btn" disabled={action.busy}>Update limit</button>
        </form>
      )}
      {card.status !== 'Cancelled' && <PurchaseSimulator card={card} onDone={onChange} />}
      <button type="button" className="btn link" aria-expanded={showHistory} onClick={() => setShowHistory(s => !s)}>{showHistory ? 'Hide' : 'Show'} card activity</button>
      {showHistory && <CardHistory cardId={card.id} />}
    </Section>
  )
}

function PurchaseSimulator({ card, onDone }: { card: Card; onDone: () => void }) {
  const [merchant, setMerchant] = useState('Corner Coffee')
  const [amount, setAmount] = useState('4.50')
  const [result, setResult] = useState<CardAuthorization | null>(null)
  const { busy, error, run } = useAction()
  async function submit(e: FormEvent) {
    e.preventDefault()
    const auth = await run(() => api.post<CardAuthorization>(`/api/cards/${card.id}/purchases`, { merchant, amount: Number(amount) }, newIdempotencyKey()))
    if (auth) { setResult(auth); onDone() }
  }
  return (
    <form className="inline-form" onSubmit={submit} aria-label="Simulate a card purchase">
      <Field label="Merchant" value={merchant} onChange={e => setMerchant(e.target.value)} />
      <Field label="Amount" inputMode="decimal" value={amount} onChange={e => setAmount(e.target.value)} />
      <button className="btn" disabled={busy}>Simulate purchase</button>
      <ErrorAlert error={error} />
      {result && <p role="status" className={result.outcome === 'Approved' ? 'ok-text' : 'bad-text'}>
        {result.outcome === 'Approved' ? `Approved · ${result.transactionReference}` : `Declined: ${declineText[result.declineReason ?? ''] ?? result.declineReason}`}
      </p>}
    </form>
  )
}

function CardHistory({ cardId }: { cardId: string }) {
  const history = useApi(s => api.get<Paged<CardAuthorization>>(`/api/cards/${cardId}/authorizations?pageSize=20`, s), [cardId])
  if (history.loading) return <Loading />
  if (!history.data?.items.length) return <Empty>No card activity.</Empty>
  return (
    <table>
      <thead><tr><th>Date</th><th>Merchant</th><th className="num">Amount</th><th>Outcome</th></tr></thead>
      <tbody>{history.data.items.map(a => (
        <tr key={a.id}><td>{formatDate(a.createdAt)}</td><td>{a.merchant}</td><td className="num"><Money amount={a.amount} currency={a.currency} /></td>
          <td><Badge value={a.outcome} /> {a.declineReason && <small>{declineText[a.declineReason] ?? a.declineReason}</small>}</td></tr>
      ))}</tbody>
    </table>
  )
}

function IssueCardForm({ accounts, onIssued }: { accounts: Account[]; onIssued: (number: string, last4: string) => void }) {
  const eligible = accounts.filter(a => (a.kind === 'Checking' || a.kind === 'Savings') && a.status === 'Active')
  const [form, setForm] = useState({ type: 'Debit', accountId: '', dailyLimit: '500', creditLimit: '1000' })
  const { busy, error, run } = useAction()
  async function submit(e: FormEvent) {
    e.preventDefault()
    const body = form.type === 'Debit'
      ? { type: 'Debit', accountId: form.accountId || eligible[0]?.id, dailyLimit: Number(form.dailyLimit) }
      : { type: 'Credit', dailyLimit: Number(form.dailyLimit), creditLimit: Number(form.creditLimit) }
    const res = await run(() => api.post<{ card: Card; fullNumber: string }>('/api/cards', body))
    if (res) onIssued(res.fullNumber, res.card.last4)
  }
  return (
    <Section title="Request a card">
      <form onSubmit={submit} noValidate>
        <ErrorAlert error={error} />
        <Select label="Card type" value={form.type} onChange={e => setForm({ ...form, type: e.target.value })}>
          <option value="Debit">Debit card</option><option value="Credit">Credit card (simulated approval)</option>
        </Select>
        {form.type === 'Debit'
          ? <Select label="Linked account" value={form.accountId} onChange={e => setForm({ ...form, accountId: e.target.value })}>
              {eligible.map(a => <option key={a.id} value={a.id}>{a.name} ({a.accountNumber})</option>)}
            </Select>
          : <Field label="Credit limit (100–5,000)" inputMode="decimal" value={form.creditLimit} onChange={e => setForm({ ...form, creditLimit: e.target.value })} />}
        <Field label="Daily spending limit" inputMode="decimal" value={form.dailyLimit} onChange={e => setForm({ ...form, dailyLimit: e.target.value })} />
        <button className="btn primary" disabled={busy || (form.type === 'Debit' && eligible.length === 0)}>Issue card</button>
        {form.type === 'Debit' && eligible.length === 0 && <p className="hint">Open an active checking or savings account first.</p>}
      </form>
    </Section>
  )
}
