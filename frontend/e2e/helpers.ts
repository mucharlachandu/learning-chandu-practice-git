import { expect, type Page } from '@playwright/test'

export const STAFF = { email: 'employee@bank.local', password: 'Employee#Passw0rd!' }
export const ADMIN = { email: 'admin@bank.local', password: 'Admin#Passw0rd!' }
export const PASSWORD = 'E2e#Customer-Pass1'

export function uniqueEmail(prefix = 'e2e') {
  return `${prefix}-${Date.now()}-${Math.floor(Math.random() * 1e6)}@example.com`
}

export async function signIn(page: Page, email: string, password: string) {
  await page.goto('/login')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible()
}

export async function signOut(page: Page) {
  await page.getByRole('button', { name: 'Sign out' }).click()
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible()
}

/** Registers, completes the profile and simulated KYC, and lands on the overview. */
export async function registerVerifiedCustomer(page: Page, firstName = 'Priya') {
  const email = uniqueEmail()
  await page.goto('/register')
  await page.getByLabel('First name').fill(firstName)
  await page.getByLabel('Last name').fill('Shah')
  await page.getByLabel('Email').fill(email)
  await page.getByLabel('Password').fill(PASSWORD)
  await page.getByRole('button', { name: 'Create profile' }).click()

  await expect(page.getByRole('heading', { name: /Your profile/ })).toBeVisible()
  await page.getByLabel('Address line 1').fill('1 Main St')
  await page.getByLabel('City').fill('Springfield')
  await page.getByLabel('State').fill('IL')
  await page.getByLabel('Postal code').fill('62701')
  await page.getByRole('button', { name: 'Save' }).click()
  await expect(page.getByText('Profile saved.')).toBeVisible()

  await page.getByLabel('Date of birth').fill('1994-06-15')
  await page.getByLabel('Government ID number (synthetic)').fill('123-45-6789')
  await page.getByRole('button', { name: 'Verify identity' }).click()
  await expect(page.getByText('Identity verified. You can now open accounts.')).toBeVisible()
  await page.getByRole('link', { name: 'Overview' }).click()
  return email
}

export async function openAccount(page: Page, kind: 'Checking' | 'Savings', nickname: string) {
  await page.getByRole('button', { name: 'Open account' }).click()
  await page.getByLabel('Account type').selectOption(kind)
  await page.getByLabel('Nickname (optional)').fill(nickname)
  await page.getByRole('button', { name: 'Open', exact: true }).click()
  await expect(page.getByRole('link', { name: new RegExp(nickname) })).toBeVisible()
}

export async function deposit(page: Page, accountNickname: string, amount: string) {
  await page.getByRole('link', { name: 'Move money' }).click()
  await page.getByRole('tab', { name: /Deposit/ }).click()
  await selectByText(page, 'To account', accountNickname)
  await page.getByLabel(/Amount/).fill(amount)
  await page.getByRole('button', { name: 'Submit' }).click()
  await expect(page.getByRole('heading', { name: 'Transaction receipt' })).toBeVisible()
}

/** Selects the first option whose text contains `text` (option labels include balances, so exact labels are impractical). */
export async function selectByText(page: Page, label: string | RegExp, text: string) {
  const select = page.getByLabel(label)
  const value = await select.locator('option', { hasText: text }).first().getAttribute('value')
  await select.selectOption(value!)
}
