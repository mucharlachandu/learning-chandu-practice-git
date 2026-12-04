import { expect, test } from '@playwright/test'
import { ADMIN, PASSWORD, STAFF, openAccount, registerVerifiedCustomer, signIn, signOut } from './helpers'

test('loan: customer applies, employee approves, customer sees disbursement and repays', async ({ page }) => {
  const email = await registerVerifiedCustomer(page, 'Marcus')
  await openAccount(page, 'Checking', 'Loan payout')

  await page.getByRole('link', { name: 'Loans' }).click()
  await page.getByLabel('Amount (500–100,000)').fill('1200')
  await page.getByLabel('Term (3–84 months)').fill('6')
  const purpose = `Laptop ${Date.now()}`
  await page.getByLabel('Purpose').fill(purpose)
  await page.getByRole('button', { name: 'Get quote' }).click()
  await expect(page.getByText(/Indicative:/)).toBeVisible()
  await page.getByRole('button', { name: 'Submit application' }).click()
  await expect(page.getByRole('link', { name: new RegExp(purpose) })).toContainText('Pending')
  await signOut(page)

  await signIn(page, STAFF.email, STAFF.password)
  await page.getByRole('link', { name: 'Loans' }).click()
  const row = page.getByRole('row', { name: new RegExp(purpose) })
  page.once('dialog', d => d.accept('9.5'))
  await row.getByRole('button', { name: 'Approve' }).click()
  await expect(page.getByRole('row', { name: new RegExp(purpose) })).toHaveCount(0) // leaves the Pending list
  await signOut(page)

  await signIn(page, email, PASSWORD)
  await expect(page.getByRole('link', { name: /Loan payout/ })).toContainText('$1,200.00')
  await page.getByRole('link', { name: 'Loans' }).click()
  await page.getByRole('link', { name: new RegExp(purpose) }).click()
  await expect(page.getByRole('heading', { name: new RegExp(purpose) })).toContainText('Active')
  await page.getByRole('button', { name: /Pay installment 1/ }).click()
  await expect(page.getByRole('row', { name: /^1 / })).toContainText('Paid')
})

test('employee freezes an account and reverses a transaction; admin reconciliation is balanced', async ({ page }) => {
  const email = await registerVerifiedCustomer(page, 'Elena')
  await openAccount(page, 'Checking', 'Watched')
  await page.getByRole('link', { name: 'Move money' }).click()
  await page.getByRole('tab', { name: /Deposit/ }).click()
  await page.getByLabel(/Amount/).fill('12345')
  await page.getByRole('button', { name: 'Submit' }).click()
  const reference = (await page.locator('.receipt-grid dd strong').textContent())!
  await signOut(page)

  await signIn(page, STAFF.email, STAFF.password)
  await expect(page.getByRole('heading', { name: 'Operations dashboard' })).toBeVisible()

  // Customer search → freeze account
  await page.getByRole('link', { name: 'Customers' }).click()
  await page.getByLabel('Name or email').fill(email)
  await page.getByRole('button', { name: 'Search' }).click()
  await expect(page.getByRole('link', { name: 'Elena Shah' })).toHaveCount(1) // wait for the filtered results
  await page.getByRole('link', { name: 'Elena Shah' }).click()
  page.once('dialog', d => d.accept('Unusual deposit'))
  await page.getByRole('button', { name: 'Freeze' }).click()
  await expect(page.getByRole('button', { name: 'Unfreeze' })).toBeVisible()

  // Large deposit is flagged; reverse it
  await page.getByRole('link', { name: 'Transactions' }).click()
  await page.getByLabel('Reference').fill(reference)
  await page.getByRole('button', { name: 'Filter' }).click()
  const row = page.getByRole('row', { name: new RegExp(reference) })
  await expect(row).toContainText('Large')
  page.once('dialog', d => d.accept('Deposit entered in error'))
  await row.getByRole('button', { name: 'Reverse' }).click()
  await expect(row).toContainText('Reversed')
  await signOut(page)

  await signIn(page, ADMIN.email, ADMIN.password)
  await page.getByRole('link', { name: 'Reconciliation' }).click()
  await page.getByRole('button', { name: 'Run reconciliation' }).click()
  await expect(page.getByText(/Ledger is balanced/)).toBeVisible()
  await page.getByRole('link', { name: 'Audit' }).click()
  await page.getByLabel('Action starts with').fill('ledger.reversal')
  await page.getByRole('button', { name: 'Search' }).click()
  await expect(page.getByRole('cell', { name: 'ledger.reversal' }).first()).toBeVisible()
})
