// Mirrors the API DTOs (see docs/API-DESIGN.md). Amounts are decimal values serialized as JSON numbers.

export interface Paged<T> { items: T[]; page: number; pageSize: number; totalCount: number; totalPages: number }

export interface Me { userId: string; email: string; displayName: string; roles: string[]; customerId: string | null }

export type CustomerStatus = 'PendingVerification' | 'Active' | 'Suspended' | 'Closed'
export interface Address { line1: string; line2?: string | null; city: string; state: string; postalCode: string; country: string }
export interface Customer {
  id: string; firstName: string; lastName: string; email: string; phone: string | null; dateOfBirth: string | null
  address: Address | null; status: CustomerStatus; kycStatus: 'NotStarted' | 'Verified' | 'Rejected'
  governmentIdLast4: string | null; kycCheckedAt: string | null; createdAt: string
}

export type AccountKind = 'Checking' | 'Savings' | 'CreditCard' | 'Internal'
export type AccountStatus = 'Active' | 'Frozen' | 'Closed'
export interface Account {
  id: string; accountNumber: string; name: string; kind: AccountKind; currency: string; status: AccountStatus
  balance: number; availableBalance: number; overdraftLimit: number; customerId: string | null; openedAt: string; closedAt: string | null
}

export type TransactionType = 'Deposit' | 'Withdrawal' | 'Transfer' | 'Reversal' | 'CardPurchase' | 'LoanDisbursement' | 'LoanRepayment'
export interface ReceiptEntry { account: string; accountName: string; direction: 'Debit' | 'Credit'; amount: number; balanceAfter: number | null }
export interface Receipt {
  id: string; reference: string; type: TransactionType; status: 'Posted' | 'Reversed'; amount: number; currency: string
  description: string; createdAt: string; entries: ReceiptEntry[]; reversalOfReference: string | null; reversedByReference: string | null
  replayed: boolean
}
export interface HistoryItem {
  transactionId: string; reference: string; type: TransactionType; description: string; direction: 'Debit' | 'Credit'
  amount: number; balanceAfter: number; currency: string; createdAt: string; reversed: boolean
}
export interface StatementLine { reference: string; type: string; description: string; direction: string; amount: number; balanceAfter: number; postedAt: string }
export interface Statement {
  account: Account; from: string; to: string; openingBalance: number; closingBalance: number
  totalCredits: number; totalDebits: number; lines: StatementLine[]
}

export interface Card {
  id: string; type: 'Debit' | 'Credit'; maskedNumber: string; last4: string; cardholderName: string; expiryMonth: number; expiryYear: number
  status: 'Active' | 'Frozen' | 'Cancelled'; dailyLimit: number; spentToday: number; accountId: string; accountNumber: string
  creditLimit: number | null; availableCredit: number | null; createdAt: string
}
export interface CardAuthorization {
  id: string; cardId: string; merchant: string; amount: number; currency: string; outcome: 'Approved' | 'Declined'
  declineReason: string | null; transactionReference: string | null; createdAt: string; replayed: boolean
}

export type LoanStatus = 'Pending' | 'Active' | 'Rejected' | 'PaidOff'
export interface Installment {
  number: number; dueDate: string; principal: number; interest: number; total: number; status: 'Due' | 'Paid'
  paidAt: string | null; transactionReference: string | null
}
export interface Loan {
  id: string; customerId: string; customerName: string | null; principal: number; currency: string; termMonths: number; purpose: string
  status: LoanStatus; annualRatePercent: number | null; outstandingPrincipal: number; monthlyPayment: number | null
  disbursementAccountId: string; disbursementAccountNumber: string | null; rejectionReason: string | null
  decidedAt: string | null; createdAt: string; installments: Installment[]
}
export interface LoanQuote { amount: number; termMonths: number; annualRatePercent: number; monthlyPayment: number; totalInterest: number; schedule: Installment[] }

export interface Notification { id: string; category: string; title: string; body: string; createdAt: string; readAt: string | null }

export interface Dashboard {
  totalCustomers: number; customersByStatus: { key: string; count: number }[]; openAccounts: number
  balances: { kind: AccountKind; currency: string; accounts: number; totalBalance: number }[]
  pendingLoans: number; outstandingLoanPrincipal: number; transactionsLast24h: number; volumeLast24h: number
  largeTransactionsLast24h: number; unreadAlerts: number; generatedAt: string
}
export interface MonitoringItem {
  id: string; reference: string; type: TransactionType; amount: number; currency: string; description: string; createdAt: string
  reversed: boolean; isReversal: boolean; large: boolean
}
export interface Reconciliation {
  balanced: boolean; accountsChecked: number; transactionsChecked: number
  totals: { currency: string; totalDebits: number; totalCredits: number; sumOfBalances: number }[]
  accountMismatches: { accountId: string; accountNumber: string; cachedBalance: number; ledgerBalance: number }[]
  unbalancedTransactions: string[]; runAt: string
}
export interface AuditLog {
  id: number; occurredAt: string; actorUserId: string | null; action: string; entityType: string; entityId: string | null
  details: string | null; correlationId: string | null; ipAddress: string | null
}
export interface User { id: string; email: string; displayName: string; roles: string[]; lockedOut: boolean; createdAt: string; lastLoginAt: string | null }
