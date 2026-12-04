# Beginner walkthrough: from one click to the database and back

**Who this is for:** you know basic programming ideas (variables, functions, `if`), but web apps, React, C# and
databases are new to you. Each technical word is explained the first time it appears, and there is a
[glossary](#glossary) at the end.

**What you will do:**
1. [Run the app](#part-1-run-the-app) on this computer.
2. [Use it like a customer](#part-2-use-it-like-a-customer).
3. [Follow one deposit of $100.00](#part-3-follow-one-deposit-through-the-code) through every layer of the code: from
   the **Submit** button to the database and back.
4. [Pause the real code](#part-4-pause-the-code-and-watch-it-run) and watch it run line by line.

The examples are real: they were captured from this app on 4 December 2026. When you try it yourself, the IDs,
references and tokens will be different. Code line numbers are from the same date and may shift a little as the code
changes.

> Open this file in VS Code's preview (**Ctrl+Shift+V**) to see the pictures. Links to code open the file at the right
> line.

## The big picture

The app is four programs talking to each other:

```
 Your browser               Vite dev server            API (C#)                   PostgreSQL
 localhost:5173             port 5173                  port 5018                  port 5432
 ┌──────────────────┐       ┌──────────────────┐       ┌──────────────────┐       ┌──────────────────┐
 │ React pages:     │ ────▶ │ sends the website│ ────▶ │ checks who you   │  SQL  │ tables of rows:  │
 │ what you see and │       │ files; forwards  │       │ are and applies  │ ────▶ │ the saved data   │
 │ click            │ ◀──── │ /api requests    │ ◀──── │ the bank's rules │ ◀──── │                  │
 └──────────────────┘  JSON └──────────────────┘  JSON └──────────────────┘       └──────────────────┘
 frontend/src               frontend/vite.config.ts    src/DigitalBank.*          (a Windows service)
```

- **Browser and React** ([frontend/src](../frontend/src)): the screens. React is a JavaScript library that builds the
  page from small functions called *components*. The code is TypeScript: JavaScript with types.
- **Vite** (`npm run dev`): a development tool. It sends the website files to your browser and forwards every request
  that starts with `/api` to the API.
- **API** ([src](../src)): a C# program built with ASP.NET Core. An *API* is a program that other programs talk to; here
  the website talks to it. It receives requests, checks them, applies the banking rules and talks to the database.
- **PostgreSQL**: the database. It stores everything in *tables* (like spreadsheets) and keeps the data when the
  programs stop.

The C# code is split into four projects, from the outside in:

| Project | Its job | Example |
|---|---|---|
| [DigitalBank.Api](../src/DigitalBank.Api) | Receives HTTP requests and sends answers | "`POST /api/transactions/deposits` runs `DepositAsync`" |
| [DigitalBank.Application](../src/DigitalBank.Application) | The steps of each feature (the *use cases*) | "Check the account is yours, lock it, post the deposit" |
| [DigitalBank.Domain](../src/DigitalBank.Domain) | The banking rules, with no database code | "Debits must equal credits", "no overdrafts" |
| [DigitalBank.Infrastructure](../src/DigitalBank.Infrastructure) | Database, sign-in, email | "Lock these rows in PostgreSQL" |

## Part 1: run the app

Everything the app needs is already installed on this computer: the .NET 10 SDK (for C#), Node.js (for the website)
and PostgreSQL (the database, which starts automatically with Windows).

1. In VS Code, open a terminal: **Terminal → New Terminal** (or **Ctrl+`**). It opens in the project folder.
2. Start the API:
   ```powershell
   dotnet run --project src/DigitalBank.Api --launch-profile http
   ```
   The first start can take a minute, because it compiles the C# code. Wait until you see:
   ```
   Now listening on: http://localhost:5018
   Application started. Press Ctrl+C to shut down.
   ```
   While starting, it connects to PostgreSQL, creates or updates the tables (*migrations*) and creates the staff
   accounts (*seeding*). Leave this terminal running.
3. Check it: open <http://localhost:5018/health/ready> in your browser. It should say **Healthy**.
4. Open a **second** terminal (the **+** button in the terminal panel) and start the website:
   ```powershell
   cd frontend
   npm run dev
   ```
   Wait for `Local: http://localhost:5173/`. Leave this terminal running too.
5. Open **<http://localhost:5173>**. You should see the Quillstone sign-in page.

To stop the app, click into each terminal and press **Ctrl+C**.

| You see | It means | Fix |
|---|---|---|
| `address already in use` or `Port 5173 is already in use` | Another copy is already running | Close the other terminal, or press Ctrl+C in it |
| `Failed to connect to 127.0.0.1:5432` | PostgreSQL is not running | Press **Win+R**, type `services.msc`, find **postgresql-x64-17** and click **Start** |
| Signing in (or any page) shows `Request failed (502)`, and the website terminal prints `http proxy error` | The website is running but the API is not, so the website has nobody to pass your request to | Start the API (step 2), wait for `Now listening on`, then try again |
| The API prints yellow `warn:` lines saying `The WebRootPath was not found` | Normal while learning: in development the website comes from `npm run dev`, not from the API | Nothing to do |
| `npm` says a module is missing | The website's packages are not installed | Run `npm install` once in the `frontend` folder |

## Part 2: use it like a customer

1. On the sign-in page, click **Open a profile**. Enter a first and last name, any email (it does not have to exist,
   for example `me@example.com`) and a password of at least 12 characters with an upper-case letter, a lower-case
   letter, a digit and a symbol (for example `Learning#2026x`). Click **Create profile**.
   *Behind the scenes:* a sign-in user and a customer profile are created. The profile starts as *pending
   verification*, so you cannot move money yet.
2. On **Your profile**, fill in the address and click **Save**. Then enter a date of birth (you must be 18 or older)
   and any made-up ID number that does **not** end in `0000`, and click **Verify identity**.
   *Behind the scenes:* this is a pretend identity check (banks call it *KYC*, "know your customer"). Only the last 4
   digits of the ID are stored. Your profile becomes **Active**.
3. Click **Overview → Open account**, choose **Checking**, type a nickname and click **Open**.
   *Behind the scenes:* a 12-digit account number is generated. Its last digit is a check digit (the Luhn formula, also
   used on payment cards) that catches most typos.
4. Click **Move money → Deposit (simulated cash)**, enter `100.00` and click **Submit**. You land on a receipt.

![The deposit form, filled in](images/walkthrough-1-deposit-form.png)

More to try: a **Transfer** between two of your accounts, a **Withdraw** of more than you have (you get an error;
[Part 3 explains it](#when-something-goes-wrong)), **Cards** (issue a card, simulate a purchase) and **Loans** (apply
for one).

To see the staff side, open a **private window** (**Ctrl+Shift+N** in Edge or Chrome) and sign in as
`admin@bank.local` with the password `Admin#Passw0rd!`. A private window keeps its own sign-in, so you can be a
customer in one window and the admin in the other. As admin you can approve your loan, read the audit log and reverse
a transaction.

Emails are not really sent. Each one is saved as an `.eml` file in the `.mail` folder at the project root. Open one in
VS Code or in a mail program.

## Part 3: follow one deposit through the code

This is the main lesson. We follow the $100.00 deposit from Part 2. These steps happen in this order:

```
  1  You click Submit                    MoveMoneyPage.tsx         (browser)
  2  The request is built and sent       api/client.ts             (browser)
  3  Vite forwards it                    vite.config.ts            (Vite, port 5173)
  4  Security checks run                 Program.cs                (API, port 5018)
  5  The address finds its C# function   CustomerEndpoints.cs      (API)
  6  The deposit use case runs           LedgerService.cs          (API)
  7  The banking rules are applied       LedgerTransaction.cs      (API)
  8  Everything is saved at once         SQL in PostgreSQL         (database)
  9  The receipt travels back            ReceiptPage.tsx           (API, then browser)
 10  The email is written afterwards     EmailOutboxWorker.cs      (API, in the background)
```

### Tools for watching

You can watch every step yourself:

- **The Network tab** in the browser. Press **F12**, open **Network** and click **Fetch/XHR** to see only the API
  calls. Each row is one request. Click a row to see its **Headers**, its **Payload** (what was sent) and its
  **Response** (what came back).
  - A red `401` for `me` when a page first loads is normal: the website asks "am I signed in?", and the answer is no
    until you sign in. In development React runs some code twice on purpose, to catch bugs, so you may see it twice.
- **The API terminal** shows what the API is doing. To also see every SQL command it sends to the database, start it
  with one extra setting:
  ```powershell
  dotnet run --project src/DigitalBank.Api --launch-profile http -- --Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command=Information
  ```
- **pgAdmin** (installed with PostgreSQL; find it in the Start menu) shows the tables. The first time, it asks you to
  choose a password for pgAdmin itself. Then right-click **Servers → Register → Server…** and enter:
  - **General → Name:** `Quillstone (local)`
  - **Connection → Host name:** `localhost`, **Port:** `5432`, **Maintenance database:** `digitalbank`,
    **Username:** `bank_app`, **Password:** `bank_app_dev_only`

  The tables are under **Quillstone (local) → Databases → digitalbank → Schemas → public → Tables**. To run SQL, click
  `digitalbank` and choose **Tools → Query Tool**.
- **Breakpoints** pause the code on a line so you can look at the values ([Part 4](#part-4-pause-the-code-and-watch-it-run)).

### Step 1: you click Submit (React, in the browser)

File: [frontend/src/pages/customer/MoveMoneyPage.tsx](../frontend/src/pages/customer/MoveMoneyPage.tsx#L10)

React basics you need here:
- A **component** is a function that returns what to show. `MoveMoneyPage` (line 10) is the whole Move money page.
  The HTML-like part (from line 43) is *JSX*: HTML written inside TypeScript.
- **State** is a value React remembers between screen updates. `useState(...)` creates one, and when it changes, React
  redraws the page. Line 15 holds the form fields; line 18 holds the idempotency key (explained below).
- Line 13 loads your accounts when the page opens (`GET /api/accounts`), to fill the **To account** list.

Pressing **Submit** runs the form's `onSubmit` (line 55), which is the `submit` function:

```tsx
26  async function submit(e: FormEvent) {
27    e.preventDefault()
28    const amount = Number(form.amount)
29    if (!/^\d+(\.\d{1,2})?$/.test(form.amount) || amount <= 0) { setError(new Error('Enter an amount greater than zero with at most two decimals.')); return }
30    const description = form.description || undefined
31    const receipt = await run(() => mode === 'transfer'
32      ? api.post<Receipt>('/api/transactions/transfers', { fromAccountId: selected, toAccountNumber: form.to.replace(/\s/g, ''), amount, description }, idempotencyKey)
33      : api.post<Receipt>(`/api/transactions/${mode === 'deposit' ? 'deposits' : 'withdrawals'}`, { accountId: selected, amount, description }, idempotencyKey))
34    if (receipt) {
35      setIdempotencyKey(newIdempotencyKey())
36      navigate(`/transactions/${receipt.reference}`, { state: { justPosted: true } })
37    }
38  }
```

| Line | What it does |
|---|---|
| 27 | Stops the browser's built-in form behaviour, which would reload the whole page. The code sends the data itself instead. |
| 28 | Turns the text `"100.00"` into the number `100`. |
| 29 | Checks the amount: digits, then optionally a dot and one or two digits, and more than zero. If it is wrong, it shows a message and stops without contacting the server. The server checks again later, because anyone can get around a check in the browser. |
| 30 | An empty description is sent as "no description". |
| 31–33 | Picks the address from the selected tab. For a deposit: `POST /api/transactions/deposits` with the account id, the amount and the description (`api.post` is step 2). `run(...)` ([ui.tsx](../frontend/src/components/ui.tsx#L104), lines 104–112) marks the form as busy, so the button shows **Processing…** and cannot be clicked twice (line 71), and shows any error above the form. |
| 34–36 | If a receipt came back: prepare a new idempotency key for the next deposit, then go to the receipt page `/transactions/TXN-…`. |

**What is the idempotency key?** Line 18 creates a random ID, a *UUID* such as `c05d7c67-aa67-485c-8532-62a8427c57e5`,
once per submission, and it travels with the request. If the same request reaches the server twice (a double click, or
a retry after a network problem), the server sees the same key and moves the money only once. Line 40 creates a new
key whenever you change a field, because then it is a different request.

### Step 2: the request is built and sent

File: [frontend/src/api/client.ts](../frontend/src/api/client.ts#L40), lines 40–68. Every page uses this one file to
talk to the API.

| Line | What it does |
|---|---|
| 41 | For requests that change something (`POST`, `PUT`, …), makes sure there is a CSRF token, fetching one from `GET /api/auth/csrf` if needed (lines 25–28). CSRF is explained below. |
| 42–45 | Builds the *headers*, extra information sent with the request: "I want JSON back", "I am sending JSON", the CSRF token and the idempotency key. |
| 47–53 | `fetch` is the browser's built-in function for sending HTTP requests. `credentials: 'same-origin'` tells the browser to attach your cookies. `JSON.stringify` turns the JavaScript object into JSON text. |
| 55–58 | Reads the answer. A status from 200 to 299 means success, and the JSON goes back to the page. |
| 60–67 | Otherwise turns the error into an `ApiError` that the page can show. If the CSRF token was out of date, it fetches a fresh one and tries once more (lines 62–65). |

This is exactly what went over the network for the real deposit, as the Network tab shows it (the long secret values
are shortened):

```http
POST /api/transactions/deposits
Accept: application/json
Content-Type: application/json
Idempotency-Key: c05d7c67-aa67-485c-8532-62a8427c57e5
X-XSRF-TOKEN: CfDJ8E9L-jsg75lN…
Cookie: __bank_af=CfDJ8E9L…; __bank_session=CfDJ8E9L…; XSRF-TOKEN=CfDJ8E9L…

{"accountId":"01a24281-5f72-7bbe-b6c1-06f7e3e62689","amount":100,"description":"My first deposit"}
```

An HTTP request has a **method** (`POST` means "do something", `GET` means "give me something"), a **path** (which
feature), **headers** and a **body**. The body here is *JSON*, a text format for data.

*Cookies* are small values your browser stores for a site and sends back with every request to it:
- `__bank_session` proves who you are. The API set it when you signed in. It is *HttpOnly*: JavaScript cannot read it,
  so a malicious script cannot steal it.
- `__bank_af` and the `X-XSRF-TOKEN` header are a matching pair that protects against **CSRF** (cross-site request
  forgery). Another website could make your browser send a request to this bank, and your cookies would go with it.
  But that site cannot read the token, so it cannot send the matching header, and the API rejects the request.
  `XSRF-TOKEN` is a readable copy of the token, set by `GET /api/auth/csrf`.

### Step 3: Vite forwards the request

File: [frontend/vite.config.ts](../frontend/vite.config.ts#L11), line 11:

```ts
proxy: { '/api': { target: 'http://localhost:5018', changeOrigin: false } },
```

Your browser only ever talks to `localhost:5173`. Vite passes each `/api/…` request to the API on port 5018 and passes
the answer back. To the browser, the website and the API look like one site, which keeps cookies and security rules
simple. In production there is no Vite: the API serves the finished website files itself.

### Step 4: the API's security checks (the pipeline)

File: [src/DigitalBank.Api/Program.cs](../src/DigitalBank.Api/Program.cs#L21)

`Program.cs` runs once, top to bottom, when the API starts:

| Lines | What it sets up |
|---|---|
| 21–105 | Registers *services*, the parts the app can ask for later: the database connection (lines 35–36), cookie sign-in (47–64), role rules (67–70), CSRF protection (71–77), rate limits (79–94). This system is called **dependency injection**: a class lists what it needs, and ASP.NET Core creates those things and hands them over. |
| 107 | Builds the app. |
| 112–119 | Updates the database tables if needed, and creates the staff users. |
| 122–132 | The **pipeline**: every request passes through these steps in order, like checkpoints at an airport. |
| 138–148 | Connects each `/api/…` address to a C# function (an *endpoint*). |
| 153 | Starts listening for requests. |

The deposit passes through the pipeline like this:

| Line | Checkpoint | What happens to the deposit |
|---|---|---|
| 123 | `UseExceptionHandler` | Watches everything after it. If any later step throws an error, the error becomes a clean JSON answer (see [When something goes wrong](#when-something-goes-wrong)). |
| 126 | `UseSecurityHeaders` | Adds protective headers to the answer ([SecurityMiddleware.cs](../src/DigitalBank.Api/Infrastructure/SecurityMiddleware.cs#L8), lines 8–26). |
| 129 | `UseAuthentication` | Reads the `__bank_session` cookie: "this is Alex Rivera, role Customer". |
| 130 | `UseAuthorization` | The deposit address requires sign-in. Alex is signed in, so the request continues. Without a session the answer would be **401**. |
| 131 | `UseRateLimiter` | Stops anyone sending hundreds of requests a second (**429**). |
| 132 | `UseApiAntiforgery` | Checks the CSRF pair from step 2 ([SecurityMiddleware.cs](../src/DigitalBank.Api/Infrastructure/SecurityMiddleware.cs#L32), lines 32–40). A missing or wrong token gives **400** `csrf_invalid`. |

### Step 5: the address finds its C# function (the endpoint)

File: [src/DigitalBank.Api/Endpoints/CustomerEndpoints.cs](../src/DigitalBank.Api/Endpoints/CustomerEndpoints.cs#L40), lines 40–54:

```csharp
42  var g = api.MapGroup("/transactions").WithTags("Transactions").RequireAuthorization();
43  g.MapPost("/deposits", async (DepositRequest r, HttpRequest http, LedgerService s, CancellationToken ct) =>
44      Created(await s.DepositAsync(r, IdempotencyKey.Require(http), ct)));
```

Line 42 groups the addresses under `/api/transactions` and requires sign-in for all of them. Lines 43–44 mean: "when a
`POST` arrives at `/api/transactions/deposits`, run this function." Your code never calls this function; ASP.NET Core
calls it and fills in the parameters:

| Parameter | Where its value comes from |
|---|---|
| `DepositRequest r` | The JSON body, turned into a C# object with `AccountId`, `Amount` and `Description`. The class is defined in [LedgerService.cs](../src/DigitalBank.Application/Ledger/LedgerService.cs#L18), lines 18–21. |
| `HttpRequest http` | The raw request, used to read the `Idempotency-Key` header. |
| `LedgerService s` | Created by dependency injection (step 4). |
| `CancellationToken ct` | Signals if the browser stops waiting. |

Two checks run before any money code:
- **Validation** ([ValidationFilter.cs](../src/DigitalBank.Api/Infrastructure/ValidationFilter.cs#L9), lines 9–24)
  reads the rules written on `DepositRequest`: `[Required]` account id, `[Range(0.01, 1000000)]` amount,
  `[StringLength(140)]` description. If one fails, the answer is **400** with a message for each field.
- **`IdempotencyKey.Require`** (lines 34–40 of the same file) insists on an `Idempotency-Key` header of 8 to 64
  letters, digits, `-` or `_`.

Lines 53–54: a new deposit answers **201 Created**. A repeat of an earlier request answers **200** with
`"replayed": true`, meaning "already done; here is the original receipt."

### Step 6: the deposit use case (LedgerService)

File: [src/DigitalBank.Application/Ledger/LedgerService.cs](../src/DigitalBank.Application/Ledger/LedgerService.cs#L48)

Money only moves through the ledger: `LedgerService` here and `LedgerTransaction.Post` in step 7. `DepositAsync`
(lines 48–59) hands its work to `RunIdempotentAsync` (lines 160–184), which wraps every money movement the same way.
Start with that wrapper:

```csharp
163  var hash = HashRequest(request);
164  if (await FindReplayAsync(idempotencyKey, hash, ct) is { } replay) return replay;
165
166  await using var tx = await db.Database.BeginTransactionAsync(ct);
167  try
168  {
169      var txn = await post(hash);
170      var accounts = db.ChangeTrackerAccounts();
171      await RecordPostingAsync(txn, accounts, ct);
172      await db.SaveChangesAsync(ct);
173      await tx.CommitAsync(ct);
174      return await queries.ReceiptAsync(txn.Id, ct);
175  }
```

| Line | What it does |
|---|---|
| 163 | Makes a fingerprint (a SHA-256 *hash*) of the request data. |
| 164 | "Did this user already send this idempotency key?" If yes, with the same data, it returns the old receipt and moves no money. With different data, it refuses (**409**). |
| 166 | Starts a **database transaction**: everything up to line 173 succeeds or fails as one. If anything fails, the database undoes all of it, so there can never be half a deposit. |
| 169 | Runs the deposit's own steps (below). |
| 170 | Collects the accounts that were locked, so the next line knows whose they are. |
| 171 | Adds an audit record, your notification and an email to the same transaction (lines 124–148). |
| 172 | Sends all the changes to the database (step 8). |
| 173 | **Commits**: makes everything permanent at once. |
| 174 | Builds the receipt to send back (step 9). |

Lines 176–183 handle a rare race: if two copies of the same request arrive at the same moment, the database lets only
one through, and the other returns the first one's receipt.

The deposit's own steps, lines 51–58:

```csharp
51  var target = await access.EnsureAccessibleAsync(r.AccountId, ct);
52  await EnsureCustomerActiveAsync(target, ct);
53  var money = Money.FromUserInput(r.Amount, target.Currency);
54  var cashId = await SystemAccountIdAsync(SystemAccounts.Cash, target.Currency, ct);
55  var locked = await db.LockAccountsAsync([target.Id, cashId], ct);
56  return LedgerTransaction.Post(TransactionType.Deposit, money.Currency,
57      [new(locked[cashId], EntryDirection.Debit, money.Amount), new(locked[target.Id], EntryDirection.Credit, money.Amount)],
58      Describe(r.Description, "Cash deposit"), user.UserId, clock.GetUtcNow(), idempotencyKey, requestHash);
```

| Line | What it does |
|---|---|
| 51 | "Is this account yours?" ([AccountAccess.cs](../src/DigitalBank.Application/Accounts/AccountAccess.cs#L36), lines 36–43). Someone else's account gives **404 Not Found** rather than "forbidden", so nobody can even find out which account ids exist. |
| 52 | Your profile must be **Active**: verified and not suspended (lines 201–207). |
| 53 | Checks the amount again: more than zero, at most 1,000,000, at most 2 decimals for USD ([Money.cs](../src/DigitalBank.Domain/Common/Money.cs#L29), lines 29–40). |
| 54 | Finds the bank's own "Simulated cash vault (USD)" account. The money has to come from somewhere. |
| 55 | **Locks** both account rows in the database (step 8). Anyone else trying to change these accounts now waits until this transaction commits. This is what stops two withdrawals at the same moment from spending the same money. |
| 56–58 | Creates the journal entry: take 100.00 from the cash vault (a *debit*) and give 100.00 to your account (a *credit*). |

**Double-entry bookkeeping, in plain words:** every movement is written twice, once where the money comes from and once
where it goes. The two sides must be equal, so money can never appear from nothing or disappear. In this app a credit
adds to an account's balance and a debit subtracts. That is why the cash vault has a negative balance: it is the mirror
image of all the cash customers have deposited. Add up every account in the bank and the total is always exactly zero.
Check it yourself in pgAdmin's Query Tool:

```sql
SELECT currency, SUM(balance) FROM accounts GROUP BY currency;
```

Every currency comes out as `0.0000`.

### Step 7: the banking rules (the Domain)

File: [src/DigitalBank.Domain/Ledger/LedgerTransaction.cs](../src/DigitalBank.Domain/Ledger/LedgerTransaction.cs#L46),
lines 46–91. This project contains no database code at all, only rules, which makes the rules easy to test (see
[LedgerTests.cs](../tests/DigitalBank.UnitTests/Domain/LedgerTests.cs)).

| Lines | What they do |
|---|---|
| 57 | Checks the shape of the journal (lines 107–124): at least 2 entries; every amount more than zero with at most 2 decimals; every account in the same currency; **total debits = total credits**. |
| 62–67 | Asks each account "is this allowed?" **before** changing anything ([Account.cs](../src/DigitalBank.Domain/Accounts/Account.cs#L121), lines 121–130). A closed account cannot move money, a frozen account cannot send money, and nobody can take out more than is available (`insufficient_funds`). Checking everything first means a failure never leaves half the changes made. |
| 69–82 | Creates the transaction: a new ID, a reference such as `TXN-261204-2XVNBW6N` (the date plus 8 random characters, skipping look-alikes such as `O` and `0`, lines 129–135), the type, the amount, who did it and when. |
| 84–89 | For each entry, changes the account's balance (credit adds, debit subtracts: [Account.cs](../src/DigitalBank.Domain/Accounts/Account.cs#L133), lines 133–137) and records the new balance on the entry as `BalanceAfter`. |

At this point nothing is in the database yet: these are C# objects in memory.

### Step 8: saving to PostgreSQL

**EF Core** (Entity Framework Core) is the translator between C# objects and database tables: it turns changes to C#
objects into SQL. `UseNpgsql` tells EF Core that the database is PostgreSQL (*Npgsql* is the .NET driver for
PostgreSQL). The running app calls it in
[Infrastructure/DependencyInjection.cs](../src/DigitalBank.Infrastructure/DependencyInjection.cs#L17) (lines 17–21) with
the connection string from [appsettings.Development.json](../src/DigitalBank.Api/appsettings.Development.json).
[DesignTimeDbContextFactory.cs](../src/DigitalBank.Infrastructure/Persistence/DesignTimeDbContextFactory.cs#L11) makes
the same call, but only for the `dotnet ef` tool, which developers use to create migrations; it never runs in the app.

The lock from step 6 is this SQL ([BankDbContext.cs](../src/DigitalBank.Infrastructure/Persistence/BankDbContext.cs#L55),
lines 55–57):

```sql
SELECT *, xmin FROM accounts WHERE id = ANY(@p0) ORDER BY id FOR UPDATE
```

`FOR UPDATE` locks the rows. `ORDER BY id` makes every request lock accounts in the same order, so two transfers can
never each wait forever for the other (a *deadlock*). `xmin` is PostgreSQL's hidden version number for a row.

When `SaveChangesAsync` runs (step 6, line 172), EF Core sends these statements. They were captured from the real
deposit and are shortened here:

```sql
UPDATE accounts SET balance = @p0 WHERE id = @p1 AND xmin = @p2;   -- two balance updates: your account (+100.00)
UPDATE accounts SET balance = @p3 WHERE id = @p4 AND xmin = @p5;   --   and the cash vault (-100.00)
INSERT INTO audit_logs (...)          VALUES (...);   -- who did what, and when
INSERT INTO email_outbox (...)        VALUES (...);   -- the email, written to a file later (step 10)
INSERT INTO ledger_transactions (...) VALUES (...);   -- the journal "header"
INSERT INTO notifications (...)       VALUES (...);   -- the message under the bell icon
INSERT INTO ledger_entries (...)      VALUES (...);   -- debit: the cash vault, 100.00
INSERT INTO ledger_entries (...)      VALUES (...);   -- credit: your account, 100.00
```

- The `@p…` values are *parameters*: they are sent separately from the SQL text, so data can never be run as SQL. That
  is what prevents *SQL injection* attacks.
- `AND xmin = @p2` means "only if nobody has changed this row since we read it", a second safety net on top of the
  lock.

Then `CommitAsync` runs, and **the database checks the rules again** with *triggers*: small programs inside PostgreSQL
that run automatically. They are defined in the
[LedgerIntegrityTriggers migration](../src/DigitalBank.Infrastructure/Persistence/Migrations/20261203225421_LedgerIntegrityTriggers.cs#L19):

| Lines | Rule the database enforces |
|---|---|
| 38–50 and 65–68 | At commit, every journal must have at least 2 entries and debits = credits; otherwise the whole transaction is rejected. |
| 70–81 | An entry's currency must match its account's and its transaction's. |
| 19–36 | The ledger and audit tables are **append-only**: rows can be added but never changed or deleted. |

Why check twice, in C# and in the database? So that even a future bug in the C# code cannot corrupt the ledger. Try
it: in pgAdmin's Query Tool, run

```sql
UPDATE ledger_entries SET amount = 1000000 WHERE id = (SELECT max(id) FROM ledger_entries);
```

and PostgreSQL refuses:

```
ERROR:  table ledger_entries is append-only: UPDATE is not allowed
```

(Only run the `SELECT` queries in this guide and this one `UPDATE`. Changing other tables by hand can break your local
data.)

These are the real rows the deposit created in `ledger_entries`:

```
 sequence |          account           | direction |  amount  | balance_after
----------+----------------------------+-----------+----------+---------------
        1 | Simulated cash vault (USD) | Debit     | 100.0000 |   -28760.7500
        2 | Everyday                   | Credit    | 100.0000 |      100.0000
```

See your own latest entries with:

```sql
SELECT t.reference, t.type, a.name AS account, e.direction, e.amount, e.balance_after
FROM ledger_entries e
JOIN ledger_transactions t ON t.id = e.transaction_id
JOIN accounts a ON a.id = e.account_id
ORDER BY e.id DESC
LIMIT 6;
```

### Step 9: the receipt travels back

After the commit, `ReceiptAsync` ([TransactionQueries.cs](../src/DigitalBank.Application/Ledger/TransactionQueries.cs#L72),
lines 72–102) reads the transaction back and builds the receipt. Only the people involved can see it (anyone else gets
**404**), and other customers' account numbers are masked (line 95). The API's real answer:

```http
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Location: /api/transactions/TXN-261204-2XVNBW6N

{
  "id": "01a24281-616b-783f-835d-4cb0d2ebfaab",
  "reference": "TXN-261204-2XVNBW6N",
  "type": "Deposit",
  "status": "Posted",
  "amount": 100,
  "currency": "USD",
  "description": "My first deposit",
  "createdAt": "2026-12-04T19:21:45.064956+00:00",
  "entries": [
    { "account": "Simulated cash vault (USD)", "accountName": "Bank", "direction": "Debit", "amount": 100, "balanceAfter": null },
    { "account": "104667158810", "accountName": "Everyday", "direction": "Credit", "amount": 100, "balanceAfter": 100 }
  ],
  "reversalOfReference": null,
  "reversedByReference": null,
  "replayed": false
}
```

Back in the browser:
1. `fetch` receives the answer, and [client.ts line 58](../frontend/src/api/client.ts#L58) hands the JSON to the page.
2. [MoveMoneyPage.tsx line 36](../frontend/src/pages/customer/MoveMoneyPage.tsx#L36) moves you to
   `/transactions/TXN-261204-2XVNBW6N`. [App.tsx line 46](../frontend/src/App.tsx#L46) says that this address shows
   `ReceiptPage`.
3. [ReceiptPage.tsx line 10](../frontend/src/pages/customer/ReceiptPage.tsx#L10) asks the API for the receipt with
   `GET /api/transactions/TXN-…` (handled on [line 49 of CustomerEndpoints.cs](../src/DigitalBank.Api/Endpoints/CustomerEndpoints.cs#L49)).
   Loading it by its address means the page also works when you reload it or open the link later.
4. Lines 14–39 turn the data into the page you see:

![The receipt page](images/walkthrough-2-receipt.png)

### Step 10: the email, afterwards

The email was saved in the `email_outbox` table inside the same transaction, but it is not written straight away. A
background worker ([EmailOutboxWorker.cs](../src/DigitalBank.Infrastructure/Email/EmailOutboxWorker.cs#L28), lines
28–39) wakes up every 2 seconds, picks up unsent emails (line 49), writes each one as an `.eml` file in the `.mail`
folder and marks it as sent.

Why not send it during the deposit? If the email failed, the deposit should not fail with it. And because the email is
saved inside the same transaction, it cannot be lost, and it cannot go out for a deposit that was undone. This pattern
is called a *transactional outbox*. The real email:

```
To: walkthrough-1796412102255@example.com
Subject: Quillstone Digital Bank: Deposit +100.00 USD

Deposit of 100.00 USD on account ****8810. New balance: 100.00 USD. Reference: TXN-261204-2XVNBW6N.
```

### When something goes wrong

Every error comes back as the same kind of JSON answer, called *Problem Details*.
[ProblemDetailsMapping.cs](../src/DigitalBank.Api/Infrastructure/ProblemDetailsMapping.cs#L19) (lines 19–34) picks the
status code for each kind of error. This is the real answer to a withdrawal of $500.00 from an account holding
$100.00:

```json
{
  "type": "https://httpstatuses.io/422",
  "title": "Business rule violated",
  "status": 422,
  "detail": "Insufficient funds in account 104667158810.",
  "code": "insufficient_funds",
  "traceId": "0HNQI7F9LN84G:00000001"
}
```

The page shows `detail` as the message, and `traceId` as a reference that matches the API's log:

![An error message above the form](images/walkthrough-3-error.png)

Where each kind of problem is caught:

| If you… | It is caught in | Answer |
|---|---|---|
| Type `abc` or `1.234` as the amount | [MoveMoneyPage.tsx line 29](../frontend/src/pages/customer/MoveMoneyPage.tsx#L29) (the browser) | A message on the page; nothing is sent |
| Send an amount of 0 straight to the API | [ValidationFilter.cs](../src/DigitalBank.Api/Infrastructure/ValidationFilter.cs#L15) | **400** `validation_failed` |
| Use the API without signing in | `UseAuthorization` ([Program.cs line 130](../src/DigitalBank.Api/Program.cs#L130)) | **401** |
| Send a request without the CSRF token | [SecurityMiddleware.cs line 37](../src/DigitalBank.Api/Infrastructure/SecurityMiddleware.cs#L37) | **400** `csrf_invalid` |
| Use another customer's account id | [AccountAccess.cs line 42](../src/DigitalBank.Application/Accounts/AccountAccess.cs#L42) | **404** `not_found` |
| Move money while staff have suspended your profile | [LedgerService.cs line 206](../src/DigitalBank.Application/Ledger/LedgerService.cs#L206) | **422** `customer_not_active` |
| Withdraw more than you have | [Account.cs line 129](../src/DigitalBank.Domain/Accounts/Account.cs#L129) | **422** `insufficient_funds` |
| Send the same request twice | [LedgerService.cs line 164](../src/DigitalBank.Application/Ledger/LedgerService.cs#L164) | **200** with `"replayed": true`; the money moved once |

## Part 4: pause the code and watch it run

Reading code is good; watching it run is better. A **breakpoint** is a marker on a line. When the program reaches that
line, it pauses, and you can look at every variable and then move forward one line at a time.

### The API (C#) in VS Code

One-time setup: install the **C#** extension by Microsoft. VS Code may show a pop-up offering the extensions this
project recommends; click **Install**. Otherwise open **Extensions** (**Ctrl+Shift+X**), search for `C#` and install
the one published by Microsoft.

1. If the API is running in a terminal, stop it with **Ctrl+C**: the debugger starts its own copy on the same port.
2. Make sure the website is running (`cd frontend`, then `npm run dev`).
3. Open [LedgerService.cs](../src/DigitalBank.Application/Ledger/LedgerService.cs#L51) and click in the margin just
   left of line number **51**. A red dot appears: that is your breakpoint.
4. Open **Run and Debug** (**Ctrl+Shift+D**), choose **API (debug)** in the list at the top and press **F5**. A
   terminal opens; wait for `Now listening on: http://localhost:5018`.
5. In the browser, make a deposit. VS Code comes to the front with line 51 highlighted. The browser keeps showing
   **Processing…** because the request is waiting for you.
6. Look around:
   - Hover over `r` to see what the browser sent (`AccountId`, `Amount`, `Description`).
   - The **Variables** panel on the left lists the values at this moment.
   - The **Call Stack** panel shows the path that led here: the endpoint, then `RunIdempotentAsync`, then this line.
7. Move forward with the keyboard:

| Key | Name | What it does |
|---|---|---|
| F10 | Step over | Runs the current line and stops on the next one |
| F11 | Step into | Goes inside the function called on this line |
| Shift+F11 | Step out | Finishes the current function and stops where it was called |
| F5 | Continue | Runs until the next breakpoint |
| Shift+F5 | Stop | Stops debugging (and the API) |

Good places for breakpoints, in the order the deposit reaches them:

| File | Line | What you see there |
|---|---|---|
| [CustomerEndpoints.cs](../src/DigitalBank.Api/Endpoints/CustomerEndpoints.cs#L44) | 44 | The request arriving, already turned into `r` |
| [LedgerService.cs](../src/DigitalBank.Application/Ledger/LedgerService.cs#L164) | 164 | The idempotency check |
| [LedgerService.cs](../src/DigitalBank.Application/Ledger/LedgerService.cs#L55) | 55 | The row lock |
| [LedgerTransaction.cs](../src/DigitalBank.Domain/Ledger/LedgerTransaction.cs#L57) | 57 | The rules being checked |
| [Account.cs](../src/DigitalBank.Domain/Accounts/Account.cs#L135) | 135 | The balance changing: hover over `Balance` before and after pressing F10 |
| [LedgerService.cs](../src/DigitalBank.Application/Ledger/LedgerService.cs#L173) | 173 | The commit: press F10, then look at the tables in pgAdmin |

### The website (TypeScript) in the browser

No setup needed:
1. In the browser, press **F12** and open the **Sources** tab.
2. Press **Ctrl+P**, type `MoveMoneyPage.tsx` and open it. You see the original code, because Vite also sends a map
   from the running code back to the source files (a *source map*).
3. Click line number **28** to set a breakpoint.
4. Click **Submit**. The page pauses. Hover over `form` to see what you typed, and step with **F10** as in VS Code.

To debug the website inside VS Code instead, keep `npm run dev` running, choose **Website in Edge (debug)** in Run and
Debug and press **F5**. Edge opens connected to VS Code, and breakpoints you set in `.tsx` files stop in the editor. Run
it together with **API (debug)**, and one deposit pauses first in the TypeScript and then in the C#.

## Part 5: explore the rest of the app the same way

Every feature follows the same path. To understand one:

1. Find its page in [frontend/src/pages](../frontend/src/pages).
2. Find the `api.get(...)` or `api.post(...)` call and note the address, for example `/api/cards`.
3. Search the C# code for the end of that address (**Ctrl+Shift+F**), for example `"/freeze"`, to find the endpoint
   in [src/DigitalBank.Api/Endpoints](../src/DigitalBank.Api/Endpoints).
4. **Ctrl+click** the service method the endpoint calls to open it.
5. Follow it into the Domain classes, and look at the tables in pgAdmin.

Where to start for each feature:

| Feature | Page | Endpoints | Use case | Rules |
|---|---|---|---|---|
| Register and sign in | [AuthPages.tsx](../frontend/src/pages/auth/AuthPages.tsx) | [AuthEndpoints.cs](../src/DigitalBank.Api/Endpoints/AuthEndpoints.cs) | ASP.NET Core Identity (built in) | Password and lockout rules in [DependencyInjection.cs](../src/DigitalBank.Infrastructure/DependencyInjection.cs#L29) |
| Open an account | [CustomerHome.tsx](../frontend/src/pages/customer/CustomerHome.tsx) | [CustomerEndpoints.cs](../src/DigitalBank.Api/Endpoints/CustomerEndpoints.cs#L24) | [AccountService.cs](../src/DigitalBank.Application/Accounts/AccountService.cs) | [Account.cs](../src/DigitalBank.Domain/Accounts/Account.cs#L43) |
| Transfer | [MoveMoneyPage.tsx](../frontend/src/pages/customer/MoveMoneyPage.tsx#L32) | [CustomerEndpoints.cs](../src/DigitalBank.Api/Endpoints/CustomerEndpoints.cs#L47) | [LedgerService.cs](../src/DigitalBank.Application/Ledger/LedgerService.cs#L75) | [LedgerTransaction.cs](../src/DigitalBank.Domain/Ledger/LedgerTransaction.cs#L46) |
| Cards | [CardsPage.tsx](../frontend/src/pages/customer/CardsPage.tsx) | [CustomerEndpoints.cs](../src/DigitalBank.Api/Endpoints/CustomerEndpoints.cs#L56) | [CardService.cs](../src/DigitalBank.Application/Cards/CardService.cs) | [Card.cs](../src/DigitalBank.Domain/Cards/Card.cs) |
| Loans | [LoansPage.tsx](../frontend/src/pages/customer/LoansPage.tsx) | [CustomerEndpoints.cs](../src/DigitalBank.Api/Endpoints/CustomerEndpoints.cs#L77) | [LoanService.cs](../src/DigitalBank.Application/Loans/LoanService.cs) | [Loan.cs](../src/DigitalBank.Domain/Loans/Loan.cs), [Amortization.cs](../src/DigitalBank.Domain/Loans/Amortization.cs) |
| Staff and admin screens | [StaffPages.tsx](../frontend/src/pages/staff/StaffPages.tsx), [AdminPages.tsx](../frontend/src/pages/admin/AdminPages.tsx) | [StaffEndpoints.cs](../src/DigitalBank.Api/Endpoints/StaffEndpoints.cs) | [AdminQueries.cs](../src/DigitalBank.Application/Administration/AdminQueries.cs) and the services above | |

The automated tests are good reading too: each test is a small, named example of one rule. Run the fast ones (no
database needed) with:

```powershell
dotnet test tests/DigitalBank.UnitTests
```

Then open [LedgerTests.cs](../tests/DigitalBank.UnitTests/Domain/LedgerTests.cs) and match each test's name to the
rule it checks.

## Glossary

| Word | Meaning |
|---|---|
| API | A program that other programs talk to over HTTP. Here: the C# server on port 5018. |
| Commit, rollback | Make a database transaction's changes permanent; undo all of them. |
| Component (React) | A function that returns one piece of the page. |
| Cookie | A small value the browser stores for a site and sends back with every request to it. |
| CSRF | Cross-site request forgery: another site tricking your browser into sending a request. Blocked by the token pair. |
| Debit, credit | The two sides of every ledger movement. In this app a credit adds to a balance and a debit subtracts. |
| Dependency injection | ASP.NET Core creates the objects a class needs and passes them in. |
| DTO | Data transfer object: a simple class shaped like the JSON that is sent, such as the receipt. |
| EF Core | Entity Framework Core: turns C# objects into SQL and database rows back into C# objects. |
| Endpoint | An address plus a method, such as `POST /api/transactions/deposits`, and the function that handles it. |
| HTTP status code | The number at the start of every answer: 2xx success, 4xx a problem with the request, 5xx a problem in the server. |
| Idempotency key | A unique ID per submission, so that a repeated request is carried out only once. |
| JSON | A text format for data, such as `{"amount": 100}`. |
| Ledger | The permanent list of every money movement. |
| Middleware | One checkpoint in the request pipeline. |
| Migration | A C# file that creates or changes database tables; migrations are applied in order. |
| Proxy | A program that passes requests on to another program (Vite passes them to the API). |
| Row lock | A "reserved" sign on a database row, so only one transaction can change it at a time. |
| SQL | The language for reading and changing database tables. |
| State (React) | A value React remembers; changing it redraws the page. |
| Transaction (database) | A group of changes that succeed or fail together. |
| Trigger | A small program inside the database that runs automatically when rows change. |
