import { useEffect, useState, type FormEvent } from 'react'
import { api } from '../../api/client'
import type { Customer } from '../../api/types'
import { useApi } from '../../components/useApi'
import { Badge, ErrorAlert, Field, Loading, Section, SuccessAlert, useAction } from '../../components/ui'

export function ProfilePage() {
  const profile = useApi(s => api.get<Customer>('/api/customers/me', s), [])
  const [form, setForm] = useState({ firstName: '', lastName: '', phone: '', line1: '', line2: '', city: '', state: '', postalCode: '', country: 'US' })
  const [kyc, setKyc] = useState({ dateOfBirth: '', governmentIdNumber: '' })
  const save = useAction()
  const verify = useAction()
  const [message, setMessage] = useState<string | null>(null)

  useEffect(() => {
    const c = profile.data
    if (c) setForm({ firstName: c.firstName, lastName: c.lastName, phone: c.phone ?? '', line1: c.address?.line1 ?? '', line2: c.address?.line2 ?? '',
      city: c.address?.city ?? '', state: c.address?.state ?? '', postalCode: c.address?.postalCode ?? '', country: c.address?.country ?? 'US' })
  }, [profile.data])

  if (profile.loading) return <Loading />
  const c = profile.data!

  async function submitProfile(e: FormEvent) {
    e.preventDefault()
    const ok = await save.run(() => api.put('/api/customers/me', {
      firstName: form.firstName, lastName: form.lastName, phone: form.phone || null,
      address: form.line1 ? { line1: form.line1, line2: form.line2 || null, city: form.city, state: form.state, postalCode: form.postalCode, country: form.country.toUpperCase() } : null,
    }))
    if (ok) { setMessage('Profile saved.'); profile.reload() }
  }

  async function submitKyc(e: FormEvent) {
    e.preventDefault()
    const result = await verify.run(() => api.post<{ verified: boolean; reason: string | null }>('/api/customers/me/verification', kyc))
    if (result) { setMessage(result.verified ? 'Identity verified. You can now open accounts.' : `Verification failed: ${result.reason}`); profile.reload() }
  }

  return (
    <>
      <h1>Your profile <Badge value={c.status} /></h1>
      {message && <SuccessAlert>{message}</SuccessAlert>}
      <div className="grid two">
        <Section title="Contact details">
          <form onSubmit={submitProfile} noValidate>
            <ErrorAlert error={save.error} />
            <div className="row">
              <Field label="First name" required value={form.firstName} onChange={e => setForm({ ...form, firstName: e.target.value })} />
              <Field label="Last name" required value={form.lastName} onChange={e => setForm({ ...form, lastName: e.target.value })} />
            </div>
            <Field label="Email" value={c.email} disabled hint="Contact the bank to change your email." />
            <Field label="Phone" type="tel" autoComplete="tel" value={form.phone} onChange={e => setForm({ ...form, phone: e.target.value })} />
            <Field label="Address line 1" autoComplete="address-line1" value={form.line1} onChange={e => setForm({ ...form, line1: e.target.value })} />
            <Field label="Address line 2" autoComplete="address-line2" value={form.line2} onChange={e => setForm({ ...form, line2: e.target.value })} />
            <div className="row">
              <Field label="City" autoComplete="address-level2" value={form.city} onChange={e => setForm({ ...form, city: e.target.value })} />
              <Field label="State" autoComplete="address-level1" value={form.state} onChange={e => setForm({ ...form, state: e.target.value })} />
            </div>
            <div className="row">
              <Field label="Postal code" autoComplete="postal-code" value={form.postalCode} onChange={e => setForm({ ...form, postalCode: e.target.value })} />
              <Field label="Country (2 letters)" autoComplete="country" maxLength={2} value={form.country} onChange={e => setForm({ ...form, country: e.target.value })} />
            </div>
            <button className="btn primary" disabled={save.busy}>Save</button>
          </form>
        </Section>
        <Section title="Identity verification" actions={<Badge value={c.kycStatus} />}>
          {c.kycStatus === 'Verified' ? <p>Verified on {new Date(c.kycCheckedAt!).toLocaleDateString()} (ID ending {c.governmentIdLast4}).</p> : (
            <form onSubmit={submitKyc} noValidate>
              <p className="hint">Simulated check: you must be 18+, have an address saved, and IDs ending in 0000 are rejected. Only the last 4 digits are stored.</p>
              <ErrorAlert error={verify.error} />
              <Field label="Date of birth" type="date" required value={kyc.dateOfBirth} onChange={e => setKyc({ ...kyc, dateOfBirth: e.target.value })} />
              <Field label="Government ID number (synthetic)" required autoComplete="off" value={kyc.governmentIdNumber} onChange={e => setKyc({ ...kyc, governmentIdNumber: e.target.value })} />
              <button className="btn primary" disabled={verify.busy}>Verify identity</button>
            </form>
          )}
        </Section>
      </div>
    </>
  )
}
