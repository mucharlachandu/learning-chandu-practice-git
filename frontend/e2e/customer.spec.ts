import { expect, test } from '@playwright/test'
import { deposit, openAccount, registerVerifiedCustomer, selectByText, signOut } from './helpers'

test('customer onboarding, deposit, transfer, receipt, history and statement', async ({ page }) => {
  await registerVerifiedCustomer(page)
  await openAccount(page, 'Checking', 'Everyday')
  await openAccount(page, 'Savings', 'Rainy day')

  await deposit(page, 'Everyday', '500.00')
  await expect(page.getByText('Transaction completed.')).toBeVisible()
  await expect(page.getByRole('definition').filter({ hasText: '$500.00' })).toBeVisible()

  // Transfer to own savings using the account shortcut chip
  await page.getByRole('link', { name: 'Move money' }).click()
  await selectByText(page, 'From account', 'Everyday')
  await page.getByRole('button', { name: 'Rainy day' }).click()
  await page.getByLabel(/Amount/).fill('125.50')
  await page.getByLabel('Description (optional)').fill('Monthly saving')
  await page.getByRole('button', { name: 'Submit' }).click()
  await expect(page.getByRole('heading', { name: 'Transaction receipt' })).toBeVisible()
  const reference = (await page.locator('.receipt-grid dd strong').textContent())!
  expect(reference).toMatch(/^TXN-\d{6}-[A-Z0-9]{8}$/)

  // Balances on the overview
  await page.getByRole('link', { name: 'Overview' }).click()
  await expect(page.getByRole('link', { name: /Everyday/ })).toContainText('$374.50')
  await expect(page.getByRole('link', { name: /Rainy day/ })).toContainText('$125.50')

  // History and statement on the account page
  await page.getByRole('link', { name: /Everyday/ }).click()
  await expect(page.getByRole('cell', { name: 'Monthly saving' })).toBeVisible()
  await expect(page.getByRole('link', { name: reference })).toBeVisible()
  await page.getByRole('button', { name: 'Generate' }).click()
  await expect(page.locator('.statement')).toContainText('Closing balance')
  await expect(page.locator('.statement')).toContainText('$374.50')

  await signOut(page)
})

test('insufficient funds and invalid amounts are explained to the user', async ({ page }) => {
  await registerVerifiedCustomer(page)
  await openAccount(page, 'Checking', 'Main')
  await deposit(page, 'Main', '20')

  await page.getByRole('link', { name: 'Move money' }).click()
  await page.getByRole('tab', { name: /Withdraw/ }).click()
  await page.getByLabel(/Amount/).fill('20.01')
  await page.getByRole('button', { name: 'Submit' }).click()
  await expect(page.getByRole('alert')).toContainText('Insufficient funds')

  await page.getByLabel(/Amount/).fill('1.001')
  await page.getByRole('button', { name: 'Submit' }).click()
  await expect(page.getByRole('alert')).toContainText('at most two decimals')
})

test('debit card: issue, simulate purchase, freeze declines, unfreeze', async ({ page }) => {
  await registerVerifiedCustomer(page)
  await openAccount(page, 'Checking', 'Spending')
  await deposit(page, 'Spending', '100')

  await page.getByRole('link', { name: 'Cards' }).click()
  await page.getByLabel('Daily spending limit').fill('50')
  await page.getByRole('button', { name: 'Issue card' }).click()
  await expect(page.getByText(/It is shown only once/)).toBeVisible()

  await page.getByLabel('Amount', { exact: true }).fill('12.40')
  await page.getByRole('button', { name: 'Simulate purchase' }).click()
  await expect(page.getByText(/^Approved · TXN-/)).toBeVisible()

  await page.getByRole('button', { name: 'Freeze card' }).click()
  await expect(page.getByRole('button', { name: 'Unfreeze card' })).toBeVisible()
  await page.getByRole('button', { name: 'Simulate purchase' }).click()
  await expect(page.getByText('Declined: Card is frozen or cancelled')).toBeVisible()

  await page.getByRole('button', { name: 'Unfreeze card' }).click()
  await page.getByLabel('Amount', { exact: true }).fill('40')
  await page.getByRole('button', { name: 'Simulate purchase' }).click()
  await expect(page.getByText('Declined: Daily limit exceeded')).toBeVisible()
})

test('protected pages redirect anonymous users to sign in', async ({ page }) => {
  await page.goto('/move-money')
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
  await page.getByLabel('Email').fill('nobody@example.com')
  await page.getByLabel('Password').fill('Wrong#Password1')
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByRole('alert')).toContainText('Email or password is incorrect')
})
